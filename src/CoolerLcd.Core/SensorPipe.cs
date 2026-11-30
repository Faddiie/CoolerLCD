using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace CoolerLcd.Core;

/// <summary>
/// The one thing the sensor service tells the app. Data only ever flows from the
/// service to the app; the service accepts no input.
/// </summary>
public static class SensorPipe
{
    public const string Name = "CoolerLCD.Sensors";
    public const int MaxLineBytes = 1024;

    private sealed record Message(float? CpuTemperature);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static byte[] Encode(float? cpuTemperature)
    {
        var value = cpuTemperature is { } t && float.IsFinite(t) ? cpuTemperature : null;
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Message(value), Json) + "\n");
    }

    /// <summary>The temperature in one line, or null if it is missing or implausible.</summary>
    public static float? Decode(ReadOnlySpan<byte> line)
    {
        try
        {
            var value = JsonSerializer.Deserialize<Message>(line, Json)?.CpuTemperature;
            return value is > 0 and < 150 ? value : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Only the system or an administrator may serve readings, so that another
    /// program cannot pose as the service.
    /// </summary>
    public static bool IsTrustedOwner(SecurityIdentifier? owner) =>
        owner is not null && (owner.IsWellKnown(WellKnownSidType.LocalSystemSid)
            || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
}

/// <summary>Publishes the CPU temperature to connected apps.</summary>
public sealed class SensorPipeServer(Func<float?> readTemperature, string name, TimeSpan interval)
{
    private const int MaxClients = 8;
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(1);

    public async Task RunAsync(CancellationToken stop)
    {
        var clients = new ConcurrentDictionary<NamedPipeServerStream, bool>();
        var publishing = PublishAsync(clients, stop);
        bool first = true;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                if (clients.Count >= MaxClients)
                {
                    await Task.Delay(500, stop);
                    continue;
                }
                var pipe = Create(first);
                try
                {
                    await pipe.WaitForConnectionAsync(stop);
                }
                catch (IOException)
                {
                    await pipe.DisposeAsync(); // the client left before we noticed it
                    continue;
                }
                catch
                {
                    await pipe.DisposeAsync();
                    throw;
                }
                first = false;
                clients[pipe] = true;
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        finally
        {
            if (stop.IsCancellationRequested)
                await publishing;
            foreach (var pipe in clients.Keys)
                await pipe.DisposeAsync();
        }
    }

    private NamedPipeServerStream Create(bool first)
    {
        var security = new PipeSecurity();
        void Allow(IdentityReference who, PipeAccessRights rights) =>
            security.AddAccessRule(new PipeAccessRule(who, rights, AccessControlType.Allow));

        using var self = WindowsIdentity.GetCurrent();
        Allow(self.User!, PipeAccessRights.FullControl);
        Allow(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl);
        Allow(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl);
        // Everyone signed in may listen, but not write or create instances.
        Allow(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.Read | PipeAccessRights.Synchronize);
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));

        var options = PipeOptions.Asynchronous;
        if (first)
            options |= PipeOptions.FirstPipeInstance; // fails if someone else took the name
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.Out,
            NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, options, 0, 4096, security);
    }

    private async Task PublishAsync(ConcurrentDictionary<NamedPipeServerStream, bool> clients, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                if (clients.IsEmpty)
                    continue; // nobody listening, so leave the hardware alone
                float? temperature = null;
                try
                {
                    temperature = readTemperature();
                }
                catch (Exception error)
                {
                    Trace.TraceWarning($"Reading the temperature failed: {error.Message}");
                }
                var line = SensorPipe.Encode(temperature);
                foreach (var pipe in clients.Keys)
                {
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    limit.CancelAfter(WriteTimeout);
                    try
                    {
                        await pipe.WriteAsync(line, limit.Token);
                    }
                    catch (Exception error) when (error is IOException or OperationCanceledException
                        or ObjectDisposedException)
                    {
                        clients.TryRemove(pipe, out _);
                        await pipe.DisposeAsync();
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
    }
}

public interface ICpuTemperatureFeed : IDisposable
{
    bool Connected { get; }

    /// <summary>The latest temperature, or null if there is no recent one.</summary>
    float? Temperature { get; }
}

/// <summary>Listens to the sensor service, reconnecting as needed.</summary>
public sealed class SensorPipeClient : ICpuTemperatureFeed
{
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(10);

    private sealed record Sample(float? Value, long At);

    private readonly string _name;
    private readonly Func<SecurityIdentifier?, bool> _trust;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _listening;
    private volatile Sample? _latest;
    private volatile bool _connected;

    public SensorPipeClient(string name = SensorPipe.Name, Func<SecurityIdentifier?, bool>? trust = null)
    {
        _name = name;
        _trust = trust ?? SensorPipe.IsTrustedOwner;
        _listening = Task.Run(ListenAsync);
    }

    public bool Connected => _connected;

    public float? Temperature =>
        _latest is { } sample && Environment.TickCount64 - sample.At < StaleAfter.TotalMilliseconds
            ? sample.Value
            : null;

    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
            return;
        _stop.Cancel();
        _listening.Wait(TimeSpan.FromSeconds(3));
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                // Anonymous: whoever serves the pipe can't act in the user's name.
                using var pipe = new NamedPipeClientStream(".", _name, PipeDirection.In,
                    PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
                // One attempt only: waiting inside Connect would keep a processor busy.
                await pipe.ConnectAsync(0, _stop.Token);
                var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
                if (_trust(owner))
                {
                    _connected = true;
                    await ReadLinesAsync(pipe);
                }
            }
            catch (Exception error) when (error is IOException or TimeoutException
                or UnauthorizedAccessException or OperationCanceledException)
            {
                // No service yet, or it stopped.
            }
            _connected = false;
            _latest = null;
            try
            {
                await Task.Delay(Retry, _stop.Token);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private async Task ReadLinesAsync(Stream pipe)
    {
        var buffer = new byte[SensorPipe.MaxLineBytes];
        int used = 0;
        while (true)
        {
            int count = await pipe.ReadAsync(buffer.AsMemory(used), _stop.Token);
            if (count == 0)
                return;
            used += count;
            int end;
            while ((end = Array.IndexOf(buffer, (byte)'\n', 0, used)) >= 0)
            {
                _latest = new Sample(SensorPipe.Decode(buffer.AsSpan(0, end)), Environment.TickCount64);
                used -= end + 1;
                Array.Copy(buffer, end + 1, buffer, 0, used);
            }
            if (used == buffer.Length)
                return; // not our service: a line should never be this long
        }
    }
}

/// <summary>Local sensors, with the CPU temperature filled in by the service when needed.</summary>
public sealed class ServiceBackedSensors(ISensorSource local, Func<ICpuTemperatureFeed> connect) : ISensorSource
{
    private ICpuTemperatureFeed? _feed;

    public IReadOnlyList<string> GpuNames => local.GpuNames;

    public bool ServiceConnected => _feed?.Connected ?? false;

    public SensorSnapshot Read(string? preferredGpu)
    {
        var snapshot = local.Read(preferredGpu);
        if (snapshot.Cpu is not { Temperature: null } cpu)
            return snapshot;
        _feed ??= connect();
        return snapshot with { Cpu = cpu with { Temperature = _feed.Temperature } };
    }

    public void Dispose()
    {
        _feed?.Dispose();
        local.Dispose();
    }
}
