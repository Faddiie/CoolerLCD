using System.Windows;
using CoolerLcd.Core;

namespace CoolerLcd.App;

public partial class App : Application
{
    private const string InstanceName = @"Local\CoolerLCD.Instance";
    private const string ShowName = @"Local\CoolerLCD.Show";

    private Mutex? _instance;
    private EventWaitHandle? _showRequest;
    private RegisteredWaitHandle? _showWait;
    private ScreenController? _controller;
    private MainWindow? _window;
    private TrayIcon? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!ClaimSingleInstance())
        {
            Shutdown();
            return;
        }

        var path = AppSettings.DefaultPath;
        var settings = AppSettings.Load(path);
        _controller = new ScreenController(settings);
        _window = new MainWindow(_controller, settings, path, new StartupEntry(Environment.ProcessPath!));
        _tray = new TrayIcon(_window.Reveal, TogglePause, Quit);
        _window.PausedChanged += _tray.ShowPaused;
        _window.HiddenToTray += _tray.ExplainHiding;
        _controller.Start();
        if (!e.Args.Contains("--minimized"))
            _window.Show();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Release();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Release();
        base.OnExit(e);
    }

    private void TogglePause() => _window?.TogglePause();

    private void Quit()
    {
        _window?.AllowClose();
        Shutdown();
    }

    private void Release()
    {
        _window?.SaveNow();
        _controller?.Dispose();
        _tray?.Dispose();
        _showWait?.Unregister(null);
        _showRequest?.Dispose();
        _instance?.Dispose();
        _controller = null;
        _tray = null;
        _showWait = null;
        _showRequest = null;
        _instance = null;
    }

    /// <summary>A second start only brings the running window forward.</summary>
    private bool ClaimSingleInstance()
    {
        try
        {
            _instance = new Mutex(true, InstanceName, out bool first);
            _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
            if (!first)
            {
                _showRequest.Set();
                return false;
            }
        }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show("CoolerLCD is already running as administrator. Open it from the tray icon.",
                "CoolerLCD");
            return false;
        }
        _showWait = ThreadPool.RegisterWaitForSingleObject(
            _showRequest, (_, _) => Dispatcher.BeginInvoke(() => _window?.Reveal()), null, -1, false);
        return true;
    }
}
