using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace CoolerLcd.Core;

/// <summary>"Start with Windows" for the signed-in user. Needs no administrator rights.</summary>
public sealed class StartupEntry(
    string program,
    string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run",
    string valueName = "CoolerLCD")
{
    private string Command => $"\"{program}\" --minimized";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath);
            return string.Equals(key?.GetValue(valueName) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        if (enabled)
            key.SetValue(valueName, Command);
        else
            key.DeleteValue(valueName, throwOnMissingValue: false);
    }
}

/// <summary>The script that downloads and installs the PawnIO driver.</summary>
public static class DriverSetup
{
    public const string ScriptName = "install-driver.ps1";

    /// <summary>
    /// The script in the app's folder, if it is safe to run with administrator
    /// rights: only from a folder that ordinary programs cannot change.
    /// </summary>
    public static string? FindScript(string appFolder)
    {
        var script = Path.Combine(appFolder, ScriptName);
        return InstallLocation.IsProtected(script) && File.Exists(script) ? script : null;
    }

    /// <summary>Opens the script in an administrator window.</summary>
    public static ProcessStartInfo StartInfo(string script) =>
        new(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            $"-NoExit -ExecutionPolicy Bypass -File \"{script}\"")
        {
            UseShellExecute = true,
            Verb = "runas",
        };
}

public static class InstallLocation
{
    /// <summary>
    /// Whether only administrators can change files at this path. A service that
    /// runs with full rights must not be started from anywhere else.
    /// </summary>
    public static bool IsProtected(string path)
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return Path.GetFullPath(path).StartsWith(
            programFiles + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
