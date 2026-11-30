using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;

namespace CoolerLcd.Core;

public enum ScreenState
{
    Starting,
    Showing,
    Paused,
    VendorAppRunning,
    NotFound,
    Error,
}

public sealed record ControllerUpdate(
    BitmapSource? Preview,
    ScreenState Screen,
    SensorSnapshot? Readings,
    IReadOnlyList<string> GpuNames,
    string? Problem,
    bool ServiceConnected = false);

/// <summary>Where the controller gets its hardware from; replaced in tests.</summary>
public sealed record ControllerHardware(
    Func<ISensorSource> OpenSensors,
    Func<IScreen?> OpenScreen,
    Func<bool> VendorAppRunning)
{
    public static ControllerHardware Real { get; } =
        new(() => new ServiceBackedSensors(new HardwareSensors(), () => new SensorPipeClient()),
            UsbScreen.TryOpen, SystemState.IsVendorAppRunning);
}

/// <summary>Reads sensors, draws, and keeps the screen fed from a background thread.</summary>
public sealed class ScreenController : IDisposable
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan VendorCheckInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);

    /// <summary>A longer gap between loop passes means the PC slept.</summary>
    private static readonly TimeSpan SleepGap = TimeSpan.FromSeconds(10);

    private readonly ControllerHardware _hardware;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _stop = new(false);
    private readonly AutoResetEvent _changed = new(false);
    private volatile AppSettings _settings;
    private volatile bool _paused;
    private volatile bool _previewWanted = true;

    // Used only by the background thread.
    private IScreen? _screen;
    private int _sentBrightness = -1;

    public ScreenController(AppSettings settings, ControllerHardware? hardware = null)
    {
        _settings = settings.Normalized();
        _hardware = hardware ?? ControllerHardware.Real;
        _thread = new Thread(Run) { IsBackground = true, Name = "screen" };
        _thread.SetApartmentState(ApartmentState.STA); // required for drawing
    }

    /// <summary>Raised on the background thread.</summary>
    public event Action<ControllerUpdate>? Updated;

    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            _changed.Set();
        }
    }

    /// <summary>Set to false while no one can see the preview, to save work.</summary>
    public bool PreviewWanted
    {
        get => _previewWanted;
        set
        {
            _previewWanted = value;
            _changed.Set();
        }
    }

    public void Start() => _thread.Start();

    public void Apply(AppSettings settings)
    {
        _settings = settings.Normalized();
        _changed.Set();
    }

    public void Dispose()
    {
        if (_stop.IsSet)
            return;
        _stop.Set();
        _changed.Set();
        if (_thread.IsAlive)
            _thread.Join(TimeSpan.FromSeconds(10));
    }

    private void Run()
    {
        var renderer = new DashboardRenderer();
        // Compressed frames, kept until anything visible changes.
        var frames = new Dictionary<int, byte[]>();
        ISensorSource? sensors = null;
        SensorSnapshot? readings = null;
        AppSettings? used = null;
        Background? background = null;
        string? backgroundPath = null, backgroundProblem = null, problem = null;
        ElementContent[] content = [];
        BitmapSource? preview = null;
        ControllerUpdate? published = null;
        int previewIndex = -1, sentIndex = -1;
        bool vendorRunning = false, sendNow = false;

        var clock = Stopwatch.StartNew();
        TimeSpan nextRead = default, nextVendorCheck = default, nextOpen = default;
        TimeSpan lastSend = default, lastPass = default, animationStart = default;

        while (!_stop.IsSet)
        {
            var settings = _settings;
            var state = ScreenState.Starting;
            var wait = TimeSpan.FromMilliseconds(250);
            try
            {
                var now = clock.Elapsed;
                if (now - lastPass > SleepGap)
                    CloseScreen(); // reconnect and wake the screen again
                lastPass = now;

                var design = settings.Design;
                bool settingsChanged = !ReferenceEquals(settings, used);
                if (settingsChanged)
                {
                    if (design.Image != backgroundPath)
                    {
                        backgroundPath = design.Image;
                        background = null;
                        backgroundProblem = null;
                        animationStart = now;
                        if (!string.IsNullOrEmpty(backgroundPath))
                        {
                            try
                            {
                                background = Background.Load(backgroundPath);
                            }
                            catch (IOException error)
                            {
                                backgroundProblem = error.Message;
                            }
                        }
                    }
                    if (settings.GpuName != used?.GpuName)
                        nextRead = now;
                }

                if (now >= nextVendorCheck)
                {
                    vendorRunning = _hardware.VendorAppRunning();
                    nextVendorCheck = now + VendorCheckInterval;
                }

                if (design.UsesSensors && now >= nextRead)
                {
                    nextRead = now + TimeSpan.FromSeconds(settings.SensorSeconds);
                    sensors ??= _hardware.OpenSensors();
                    readings = sensors.Read(settings.GpuName);
                }

                var latest = FrameContent.From(settings, design.UsesSensors ? readings : null, DateTime.Now);
                bool contentChanged = !latest.AsSpan().SequenceEqual(content);
                if (contentChanged)
                    content = latest;
                if (contentChanged || settingsChanged)
                {
                    frames.Clear();
                    previewIndex = -1;
                    sendNow = true;
                    used = settings;
                }

                var (index, left) = background?.FrameAt((long)(clock.Elapsed - animationStart).TotalMilliseconds)
                    ?? (0, long.MaxValue);
                bool wantPreview = _previewWanted && previewIndex != index;
                if (!frames.TryGetValue(index, out var stream) || wantPreview)
                {
                    var picture = renderer.Draw(design, content, background?.Frames[index]);
                    stream = LcdProtocol.Image(
                        DashboardRenderer.EncodeJpeg(picture, settings.Rotation, settings.Quality));
                    frames[index] = stream;
                    preview = picture;
                    previewIndex = index;
                }

                bool animated = background?.IsAnimated == true;
                var repeat = TimeSpan.FromSeconds(1.0 / settings.FramesPerSecond);
                var shortest = TimeSpan.FromSeconds(1.0 / (animated ? settings.AnimationFps : 30));

                if (vendorRunning)
                {
                    CloseScreen();
                    state = ScreenState.VendorAppRunning;
                    problem = null;
                }
                else if (_paused)
                {
                    state = ScreenState.Paused;
                }
                else
                {
                    now = clock.Elapsed;
                    bool fresh = sendNow || (animated && index != sentIndex);
                    bool due = _screen is null || now - lastSend >= repeat || (fresh && now - lastSend >= shortest);
                    if (due)
                    {
                        if (_screen is null && now >= nextOpen)
                        {
                            nextOpen = now + RetryInterval;
                            _screen = _hardware.OpenScreen();
                            _screen?.Send(LcdProtocol.Wake());
                        }
                        if (_screen is not null)
                        {
                            if (_sentBrightness != settings.Brightness)
                            {
                                _screen.Send(LcdProtocol.Brightness(settings.Brightness));
                                _sentBrightness = settings.Brightness;
                            }
                            lastSend = clock.Elapsed;
                            _screen.Send(stream!);
                            sentIndex = index;
                            sendNow = false;
                            problem = null;
                        }
                    }
                }

                // Sleep until the next repeat or the next animation frame.
                if (_screen is not null && !_paused)
                {
                    var since = clock.Elapsed - lastSend;
                    wait = repeat - since;
                    if (animated)
                    {
                        // Asked again because sending a frame takes a while.
                        var (current, remaining) = background!.FrameAt(
                            (long)(clock.Elapsed - animationStart).TotalMilliseconds);
                        var nextFrame = current != sentIndex
                            ? TimeSpan.Zero
                            : TimeSpan.FromMilliseconds(remaining);
                        var allowed = shortest - since;
                        if (allowed > nextFrame)
                            nextFrame = allowed;
                        if (nextFrame < wait)
                            wait = nextFrame;
                    }
                    else if (sendNow)
                    {
                        wait = shortest - since;
                    }
                }
                else if (animated && _previewWanted)
                {
                    wait = TimeSpan.FromMilliseconds(Math.Max(left, shortest.TotalMilliseconds));
                }

                if (state == ScreenState.Starting)
                    state = _screen is not null ? ScreenState.Showing
                        : problem is not null ? ScreenState.Error
                        : ScreenState.NotFound;
            }
            catch (Exception error) // the loop must survive any hardware hiccup
            {
                CloseScreen();
                problem = error.Message;
                state = ScreenState.Error;
                nextRead = clock.Elapsed + RetryInterval;
                nextOpen = clock.Elapsed + RetryInterval;
                wait = TimeSpan.FromMilliseconds(250);
            }

            var update = new ControllerUpdate(preview, state,
                settings.Design.UsesSensors ? readings : null, sensors?.GpuNames ?? [],
                problem ?? backgroundProblem, sensors?.ServiceConnected ?? false);
            // While hidden, only changes of state are worth reporting.
            if (update != published && (_previewWanted || published?.Screen != state))
            {
                published = update;
                Updated?.Invoke(update);
            }

            if (wait > TimeSpan.Zero)
                _changed.WaitOne(wait < LongestWait ? wait : LongestWait);
        }

        try
        {
            if (_settings.ScreenOffOnExit)
                _screen?.Send(LcdProtocol.ScreenOff());
        }
        catch (IOException)
        {
            // Leaving anyway.
        }
        finally
        {
            CloseScreen();
            sensors?.Dispose();
        }
    }

    private void CloseScreen()
    {
        _screen?.Dispose();
        _screen = null;
        _sentBrightness = -1;
    }
}
