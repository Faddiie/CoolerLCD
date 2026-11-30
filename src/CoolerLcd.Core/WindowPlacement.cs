using System.IO;
using System.Text.Json;
using System.Windows;

namespace CoolerLcd.Core;

/// <summary>Where the settings window was, so that it opens the same way again.</summary>
public sealed record WindowPlacement(double Left, double Top, double Width, double Height, bool Maximized)
{
    public static WindowPlacement? Load(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 4096)
                return null;
            var loaded = JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(path));
            return loaded is { Width: > 0, Height: > 0 } ? loaded : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this));
    }

    /// <summary>
    /// The saved place, or a centred default, kept small enough for the screen
    /// and far enough onto it that the title bar can be reached.
    /// </summary>
    /// <param name="work">The main screen without the taskbar.</param>
    /// <param name="desktop">The area covered by all screens.</param>
    public static WindowPlacement Fit(WindowPlacement? saved, Size preferred, Rect work, Rect desktop)
    {
        double width = Math.Min(saved?.Width ?? preferred.Width, desktop.Width);
        double height = Math.Min(saved?.Height ?? preferred.Height, desktop.Height);
        bool reachable = saved is not null
            && saved.Left + width > desktop.Left + 100 && saved.Left < desktop.Right - 100
            && saved.Top >= desktop.Top - 8 && saved.Top < desktop.Bottom - 60;
        if (reachable)
            return saved! with { Width = width, Height = height };
        width = Math.Min(width, work.Width);
        height = Math.Min(height, work.Height);
        return new WindowPlacement(work.Left + (work.Width - width) / 2, work.Top + (work.Height - height) / 2,
            width, height, saved?.Maximized ?? false);
    }
}
