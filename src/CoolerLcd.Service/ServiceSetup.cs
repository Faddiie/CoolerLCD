using System.Diagnostics;
using System.IO;
using CoolerLcd.Core;

namespace CoolerLcd.Service;

/// <summary>Registers and removes the service using Windows' own sc.exe.</summary>
internal static class ServiceSetup
{
    public const string Name = "CoolerLcdSensors";
    private const int NotFound = 1060;
    private const int NotRunning = 1062;

    public static int Install(string program)
    {
        if (!SystemState.IsAdministrator())
            return Fail("Installing needs an administrator window.");
        if (!InstallLocation.IsProtected(program))
            return Fail("Install CoolerLCD under Program Files first. The service runs with full rights, " +
                "so it must not run from a folder that ordinary programs can change.");

        // The quotes matter: without them a path with spaces can start the wrong program.
        if (Sc("create", Name, "binPath=", $"\"{program}\" run", "start=", "auto",
                "DisplayName=", "CoolerLCD sensors") is var created && created != 0)
            return Fail($"Creating the service failed (code {created}).");
        Sc("description", Name, "Reads the CPU temperature for the CoolerLCD app.");
        Sc("failure", Name, "reset=", "86400", "actions=", "restart/5000/restart/60000//");
        if (Sc("start", Name) is var started && started != 0)
            return Fail($"The service was created but did not start (code {started}).");
        Console.WriteLine("Sensor service installed and started.");
        return 0;
    }

    public static int Uninstall()
    {
        if (!SystemState.IsAdministrator())
            return Fail("Removing needs an administrator window.");
        int stopped = Sc("stop", Name);
        if (stopped == NotFound)
        {
            Console.WriteLine("The sensor service is not installed.");
            return 0;
        }
        // Wait for it to stop so that its files can be replaced.
        var waited = Stopwatch.StartNew();
        while (stopped != NotRunning && waited.Elapsed < TimeSpan.FromSeconds(20))
        {
            Thread.Sleep(500);
            stopped = Sc("stop", Name);
        }
        if (Sc("delete", Name) is var deleted && deleted != 0)
            return Fail($"Removing the service failed (code {deleted}).");
        Console.WriteLine("Sensor service removed.");
        return 0;
    }

    private static int Sc(params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
