using System.Drawing;
using Forms = System.Windows.Forms;

namespace CoolerLcd.App;

/// <summary>The icon near the clock, which keeps the app reachable while hidden.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _pause;
    private readonly Icon _image = LoadIcon();
    private bool _explained;

    public TrayIcon(Action open, Action togglePause, Action exit)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => open());
        _pause = new Forms.ToolStripMenuItem("Pause", null, (_, _) => togglePause());
        menu.Items.Add(_pause);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exit());
        _icon = new Forms.NotifyIcon
        {
            Icon = _image,
            Text = "CoolerLCD",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => open();
    }

    public void ShowPaused(bool paused) => _pause.Text = paused ? "Resume" : "Pause";

    public void ExplainHiding()
    {
        if (_explained)
            return;
        _explained = true;
        _icon.ShowBalloonTip(4000, "CoolerLCD is still running",
            "Right-click the tray icon to exit.", Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image.Dispose();
    }

    /// <summary>The app's own icon, at the size the tray uses on this display.</summary>
    private static Icon LoadIcon()
    {
        var resource = System.Windows.Application.GetResourceStream(
            new Uri("pack://application:,,,/CoolerLCD;component/coolerlcd.ico"))!;
        using var stream = resource.Stream;
        return new Icon(stream, Forms.SystemInformation.SmallIconSize);
    }
}
