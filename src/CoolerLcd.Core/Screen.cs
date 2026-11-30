using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CoolerLcd.Core;

/// <summary>An open connection to the cooler's screen.</summary>
public interface IScreen : IDisposable
{
    /// <summary>Sends one command or image stream. Throws IOException on failure.</summary>
    void Send(byte[] stream);
}

public sealed class UsbScreen : IScreen
{
    private const double ChunkPauseMs = 3; // pause between reports, as other drivers do

    private readonly HidWriter _writer;
    private readonly PreciseDelay _delay = new();

    private UsbScreen(HidWriter writer) => _writer = writer;

    /// <summary>The screen, or null if no supported screen is plugged in.</summary>
    public static IScreen? TryOpen()
    {
        var match = HidEnumerator.Find(LcdProtocol.VendorId, LcdProtocol.ProductId)
            .FirstOrDefault(d => d.OutputReportLength == LcdProtocol.ReportSize);
        return match is null ? null : new UsbScreen(new HidWriter(match));
    }

    public void Send(byte[] stream)
    {
        foreach (var report in LcdProtocol.Reports(stream))
        {
            _writer.Write(report);
            _delay.Wait(ChunkPauseMs);
        }
    }

    public void Dispose()
    {
        _writer.Dispose();
        _delay.Dispose();
    }
}

/// <summary>
/// Waits a few milliseconds accurately. An ordinary sleep can last five times as
/// long, which would limit how fast animations play.
/// </summary>
public sealed class PreciseDelay : IDisposable
{
    private const uint HighResolution = 0x2;
    private const uint AllAccess = 0x1F0003;

    private readonly TimerHandle? _timer;

    public PreciseDelay()
    {
        var handle = CreateWaitableTimerExW(IntPtr.Zero, null, HighResolution, AllAccess);
        if (handle != IntPtr.Zero) // unavailable before Windows 10 version 1803
            _timer = new TimerHandle(handle);
    }

    public void Wait(double milliseconds)
    {
        if (_timer is not null)
        {
            long due = -(long)(milliseconds * TimeSpan.TicksPerMillisecond); // negative means "from now"
            if (SetWaitableTimer(_timer.SafeWaitHandle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
            {
                _timer.WaitOne(1000);
                return;
            }
        }
        Thread.Sleep((int)Math.Ceiling(milliseconds));
    }

    public void Dispose() => _timer?.Dispose();

    private sealed class TimerHandle : WaitHandle
    {
        public TimerHandle(IntPtr handle) => SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr security, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(
        SafeWaitHandle timer, ref long due, int period, IntPtr routine, IntPtr argument, bool resume);
}
