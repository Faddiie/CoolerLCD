using System.Globalization;

namespace CoolerLcd.Core;

public enum Heat
{
    /// <summary>Not a temperature.</summary>
    None,
    Unknown,
    Cool,
    Warm,
    Hot,
}

/// <summary>What one element currently shows.</summary>
/// <param name="Text">Words to draw, if the element has any.</param>
/// <param name="Fill">How full a gauge or bar is, 0 to 100.</param>
public readonly record struct ElementContent(string? Text, int Fill, Heat Heat);

public static class FrameContent
{
    private const float GaugeLow = 20;
    private const float GaugeHigh = 100;

    /// <summary>One entry per element of the design. Equal content looks the same.</summary>
    public static ElementContent[] From(AppSettings settings, SensorSnapshot? readings, DateTime now) =>
        settings.Design.Elements.Select(element => Of(element, settings, readings, now)).ToArray();

    private static ElementContent Of(
        ScreenElement element, AppSettings settings, SensorSnapshot? readings, DateTime now)
    {
        switch (element.Kind)
        {
            case ElementKind.Text:
                return new(element.Text, 0, Heat.None);
            case ElementKind.Clock:
                return new(now.ToString("t", CultureInfo.CurrentCulture), 0, Heat.None);
            case ElementKind.Date:
                return new(now.ToString("ddd d MMM", CultureInfo.CurrentCulture), 0, Heat.None);
            case ElementKind.Line:
                return new(null, 100, Heat.None);
        }

        var device = element.Source switch
        {
            SensorSource.Cpu => readings?.Cpu,
            SensorSource.Gpu => readings?.Gpu,
            _ => null,
        };
        if (element.Metric == SensorMetric.Load)
        {
            var load = element.Source == SensorSource.Memory ? readings?.MemoryLoad : device?.Load;
            return load is { } percent
                ? new(Words(element, $"{Round(percent)}%"), Math.Clamp(Round(percent), 0, 100), Heat.None)
                : new(Words(element, "--"), 0, Heat.None);
        }

        if (device?.Temperature is not { } celsius)
            return new(Words(element, "--"), 0, Heat.Unknown);
        int whole = Round(celsius);
        var heat = whole >= settings.HotAt ? Heat.Hot : whole >= settings.WarmAt ? Heat.Warm : Heat.Cool;
        int fill = Round(Math.Clamp((celsius - GaugeLow) / (GaugeHigh - GaugeLow), 0, 1) * 100);
        int shown = settings.Fahrenheit ? Round(celsius * 9 / 5 + 32) : whole;
        return new(Words(element, $"{shown}°"), fill, heat);
    }

    private static string? Words(ScreenElement element, string value) =>
        element.Kind == ElementKind.Value ? element.Text + value : null;

    private static int Round(float value) => (int)MathF.Round(value, MidpointRounding.AwayFromZero);
}
