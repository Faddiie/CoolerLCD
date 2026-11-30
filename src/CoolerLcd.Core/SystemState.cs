using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace CoolerLcd.Core;

/// <summary>Facts about the PC that decide what the app can do.</summary>
public static class SystemState
{
    public const string DriverWebsite = "https://pawnio.eu/";

    private const string VendorProcess = "ID-COOLING";
    private const string DriverKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool IsDriverInstalled()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = root.OpenSubKey(DriverKey);
            if (key is not null)
                return true;
        }
        return false;
    }

    /// <summary>Share of system memory in use, in percent.</summary>
    public static float? MemoryLoad()
    {
        var status = new MemoryStatus { Length = Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? status.Load : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public int Length;
        public int Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage;
        public ulong TotalVirtual, AvailableVirtual, AvailableExtended;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    /// <summary>The manufacturer's app draws on the same screen, so only one may run.</summary>
    public static bool IsVendorAppRunning()
    {
        var processes = Process.GetProcessesByName(VendorProcess);
        foreach (var process in processes)
            process.Dispose();
        return processes.Length > 0;
    }
}
