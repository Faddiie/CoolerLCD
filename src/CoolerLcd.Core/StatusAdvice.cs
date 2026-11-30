namespace CoolerLcd.Core;

/// <summary>Plain-language status for the user, and which fix to offer.</summary>
public sealed record StatusAdvice(string Screen, string? CpuHelp, bool OfferDriver)
{
    public static StatusAdvice For(ControllerUpdate update, bool driverInstalled)
    {
        var screen = update.Screen switch
        {
            ScreenState.Showing => "Showing on your cooler.",
            ScreenState.Paused => "Paused. The cooler keeps its last picture or goes blank.",
            ScreenState.VendorAppRunning => "Waiting: quit the ID-COOLING app, which uses the same screen.",
            ScreenState.NotFound => "No supported screen found. Check the cooler's USB cable.",
            ScreenState.Error => "The screen stopped responding. Trying again.",
            _ => "Starting…",
        };

        if (update.Readings is null || update.Readings.Cpu?.Temperature is not null)
            return new StatusAdvice(screen, null, false);
        if (!driverInstalled)
            return new StatusAdvice(screen, "CPU temperature needs the free PawnIO driver.", true);
        if (!update.ServiceConnected)
            return new StatusAdvice(screen,
                "CPU temperature needs the CoolerLCD sensor service. Run the installer to add it.", false);
        return new StatusAdvice(screen, "No CPU temperature from the sensor service yet.", false);
    }
}
