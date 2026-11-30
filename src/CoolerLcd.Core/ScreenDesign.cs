namespace CoolerLcd.Core;

public enum ElementKind
{
    /// <summary>A reading as a number.</summary>
    Value,

    /// <summary>A reading as an arc.</summary>
    Gauge,

    /// <summary>A reading as a horizontal bar.</summary>
    Bar,
    Text,
    Clock,
    Date,
    Line,
}

public enum SensorSource
{
    Cpu,
    Gpu,
    Memory,
}

public enum SensorMetric
{
    Temperature,
    Load,
}

public enum ImageFit
{
    /// <summary>Cover the screen, cropping the longer side.</summary>
    Fill,

    /// <summary>Show the whole picture.</summary>
    Fit,
    Stretch,
}

/// <summary>One thing drawn on the screen. Positions are in screen pixels (0 to 240).</summary>
public sealed record ScreenElement
{
    public ElementKind Kind { get; init; } = ElementKind.Text;
    public SensorSource Source { get; init; } = SensorSource.Cpu;
    public SensorMetric Metric { get; init; } = SensorMetric.Temperature;

    /// <summary>Centre of the element; for a gauge, the centre of its circle.</summary>
    public int X { get; init; } = 120;

    public int Y { get; init; } = 120;

    /// <summary>Letter height, or thickness for gauges, bars and lines.</summary>
    public int Size { get; init; } = 24;

    /// <summary>Radius of a gauge, or width of a bar or line.</summary>
    public int Length { get; init; } = 100;

    /// <summary>Where a gauge begins, in degrees clockwise from 3 o'clock.</summary>
    public int Start { get; init; } = 135;

    /// <summary>How far a gauge runs; negative runs anticlockwise.</summary>
    public int Sweep { get; init; } = 270;

    /// <summary>"#RRGGBB", or null to choose automatically.</summary>
    public string? Color { get; init; }

    /// <summary>The words of a text element, or what precedes a value.</summary>
    public string Text { get; init; } = "";

    public bool Bold { get; init; } = true;

    public bool ShowsReading => Kind is ElementKind.Value or ElementKind.Gauge or ElementKind.Bar;

    public ScreenElement Normalized()
    {
        var source = Enum.IsDefined(Source) ? Source : SensorSource.Cpu;
        var metric = Enum.IsDefined(Metric) ? Metric : SensorMetric.Temperature;
        var text = Text ?? "";
        return this with
        {
            Kind = Enum.IsDefined(Kind) ? Kind : ElementKind.Text,
            Source = source,
            // Memory has no temperature.
            Metric = source == SensorSource.Memory ? SensorMetric.Load : metric,
            X = Math.Clamp(X, 0, LcdProtocol.ScreenSize),
            Y = Math.Clamp(Y, 0, LcdProtocol.ScreenSize),
            Size = Math.Clamp(Size, 1, 120),
            Length = Math.Clamp(Length, 4, 240),
            Start = Math.Clamp(Start, 0, 359),
            Sweep = Math.Clamp(Sweep, -360, 360),
            Color = ScreenDesign.IsColor(Color) ? Color : null,
            Text = text.Length > 60 ? text[..60] : text,
        };
    }
}

/// <summary>What the cooler shows: a background and any number of elements.</summary>
public sealed record ScreenDesign
{
    public const int MaxElements = 40;

    /// <summary>Show only the background, without readings or dimming.</summary>
    public bool PictureOnly { get; init; }

    public string BackgroundColor { get; init; } = "#080B12";

    /// <summary>A picture or animated GIF.</summary>
    public string? Image { get; init; }

    public ImageFit Fit { get; init; } = ImageFit.Fill;
    public int Zoom { get; init; } = 100;
    public int OffsetX { get; init; }
    public int OffsetY { get; init; }

    /// <summary>How much the picture is darkened behind readings, in percent.</summary>
    public int Dim { get; init; } = 50;

    public string CoolColor { get; init; } = "#3CC8FF";
    public string WarmColor { get; init; } = "#FFB41E";
    public string HotColor { get; init; } = "#FF3C32";
    public string TrackColor { get; init; } = "#262E3E";
    public string Font { get; init; } = "Segoe UI";
    public IReadOnlyList<ScreenElement> Elements { get; init; } = Presets.Classic();

    /// <summary>Whether sensors need to be read at all.</summary>
    public bool UsesSensors => !PictureOnly && Elements.Any(e => e.ShowsReading);

    public static bool IsColor(string? text) =>
        text is { Length: 7 } && text[0] == '#' && text.Skip(1).All(char.IsAsciiHexDigit);

    public ScreenDesign Normalized()
    {
        var defaults = new ScreenDesign();
        static string Color(string? value, string fallback) => IsColor(value) ? value! : fallback;
        return this with
        {
            BackgroundColor = Color(BackgroundColor, defaults.BackgroundColor),
            CoolColor = Color(CoolColor, defaults.CoolColor),
            WarmColor = Color(WarmColor, defaults.WarmColor),
            HotColor = Color(HotColor, defaults.HotColor),
            TrackColor = Color(TrackColor, defaults.TrackColor),
            Fit = Enum.IsDefined(Fit) ? Fit : ImageFit.Fill,
            Zoom = Math.Clamp(Zoom, 25, 400),
            OffsetX = Math.Clamp(OffsetX, -240, 240),
            OffsetY = Math.Clamp(OffsetY, -240, 240),
            Dim = Math.Clamp(Dim, 0, 95),
            Font = string.IsNullOrWhiteSpace(Font) || Font.Length > 100 ? defaults.Font : Font,
            Elements = (Elements ?? []).Where(e => e is not null).Take(MaxElements)
                .Select(e => e.Normalized()).ToArray(),
        };
    }

    public bool Equals(ScreenDesign? other) =>
        other is not null && (this with { Elements = other.Elements }).SameScalars(other)
        && Elements.SequenceEqual(other.Elements);

    public override int GetHashCode() => HashCode.Combine(PictureOnly, Image, Zoom, Dim, Font, Elements.Count);

    private bool SameScalars(ScreenDesign o) =>
        PictureOnly == o.PictureOnly && BackgroundColor == o.BackgroundColor && Image == o.Image && Fit == o.Fit
        && Zoom == o.Zoom && OffsetX == o.OffsetX && OffsetY == o.OffsetY && Dim == o.Dim
        && CoolColor == o.CoolColor && WarmColor == o.WarmColor && HotColor == o.HotColor
        && TrackColor == o.TrackColor && Font == o.Font;
}

/// <summary>Ready-made layouts to start from.</summary>
public static class Presets
{
    private const string Grey = "#96A2B9";

    public static IReadOnlyList<(string Name, Func<IReadOnlyList<ScreenElement>> Make)> All { get; } =
    [
        ("CPU and GPU", () => Classic()),
        ("CPU and GPU, no load", () => Classic(showLoad: false)),
        ("One big temperature", Single),
        ("Double ring", Rings),
        ("Four readings", Four),
        ("Clock", ClockFace),
        ("Empty", () => []),
    ];

    public static IReadOnlyList<ScreenElement> Classic(
        SensorSource top = SensorSource.Cpu, SensorSource bottom = SensorSource.Gpu, bool showLoad = true)
    {
        var elements = new List<ScreenElement>
        {
            Gauge(top, 108, 11, 195, 150),
            Gauge(bottom, 108, 11, 165, -150),
            new() { Kind = ElementKind.Line, Y = 120, Size = 2, Length = 120 },
        };
        foreach (var (source, centre) in new[] { (top, 70), (bottom, 172) })
        {
            elements.Add(Label(Name(source), centre - 39, 19));
            elements.Add(Number(source, SensorMetric.Temperature, 120, centre - 2, 60));
            if (showLoad)
                elements.Add(Number(source, SensorMetric.Load, 120, centre + 37, 16) with
                {
                    Text = "load ",
                    Bold = false,
                });
        }
        return elements;
    }

    private static IReadOnlyList<ScreenElement> Single() =>
    [
        Gauge(SensorSource.Cpu, 106, 16, 135, 270),
        Label("CPU", 62, 24),
        Number(SensorSource.Cpu, SensorMetric.Temperature, 120, 122, 88),
        Number(SensorSource.Cpu, SensorMetric.Load, 120, 188, 22),
    ];

    private static IReadOnlyList<ScreenElement> Rings() =>
    [
        Gauge(SensorSource.Cpu, 110, 12, 135, 270),
        Gauge(SensorSource.Gpu, 92, 12, 135, 270),
        Label("CPU", 70, 15),
        Number(SensorSource.Cpu, SensorMetric.Temperature, 120, 98, 40),
        Number(SensorSource.Gpu, SensorMetric.Temperature, 120, 145, 40),
        Label("GPU", 173, 15),
    ];

    private static IReadOnlyList<ScreenElement> Four()
    {
        var cells = new (string Title, SensorSource Source, SensorMetric Metric, int X, int Y)[]
        {
            ("CPU", SensorSource.Cpu, SensorMetric.Temperature, 72, 68),
            ("GPU", SensorSource.Gpu, SensorMetric.Temperature, 168, 68),
            ("CPU", SensorSource.Cpu, SensorMetric.Load, 72, 152),
            ("RAM", SensorSource.Memory, SensorMetric.Load, 168, 152),
        };
        var elements = new List<ScreenElement>
        {
            new() { Kind = ElementKind.Line, Y = 120, Size = 2, Length = 180 },
        };
        foreach (var cell in cells)
        {
            elements.Add(Label(cell.Title, cell.Y - 20, 15) with { X = cell.X });
            elements.Add(Number(cell.Source, cell.Metric, cell.X, cell.Y + 12, 36));
        }
        return elements;
    }

    private static IReadOnlyList<ScreenElement> ClockFace() =>
    [
        new() { Kind = ElementKind.Date, Y = 62, Size = 20, Color = Grey, Bold = false },
        new() { Kind = ElementKind.Clock, Y = 112, Size = 62, Color = "#FFFFFF" },
        Label("CPU", 164, 14) with { X = 78 },
        Number(SensorSource.Cpu, SensorMetric.Temperature, 78, 188, 30),
        Label("GPU", 164, 14) with { X = 162 },
        Number(SensorSource.Gpu, SensorMetric.Temperature, 162, 188, 30),
    ];

    private static string Name(SensorSource source) => source switch
    {
        SensorSource.Cpu => "CPU",
        SensorSource.Gpu => "GPU",
        _ => "RAM",
    };

    private static ScreenElement Gauge(SensorSource source, int radius, int thickness, int start, int sweep) => new()
    {
        Kind = ElementKind.Gauge,
        Source = source,
        Metric = source == SensorSource.Memory ? SensorMetric.Load : SensorMetric.Temperature,
        Length = radius,
        Size = thickness,
        Start = start,
        Sweep = sweep,
    };

    private static ScreenElement Label(string text, int y, int size) =>
        new() { Kind = ElementKind.Text, Text = text, Y = y, Size = size, Color = Grey };

    private static ScreenElement Number(SensorSource source, SensorMetric metric, int x, int y, int size) => new()
    {
        Kind = ElementKind.Value,
        Source = source,
        Metric = source == SensorSource.Memory ? SensorMetric.Load : metric,
        X = x,
        Y = y,
        Size = size,
    };
}
