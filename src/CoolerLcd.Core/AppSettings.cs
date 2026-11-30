using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CoolerLcd.Core;

public sealed record AppSettings
{
    public const int MaxFramesPerSecond = 10;
    public const int MaxAnimationFps = 30;
    public const int MinThreshold = 30;
    public const int MaxThreshold = 110;
    public const int MaxSensorSeconds = 10;
    private const long MaxFileBytes = 256 * 1024;

    public int Brightness { get; init; } = 80;

    /// <summary>How often a still picture is sent again.</summary>
    public int FramesPerSecond { get; init; } = 5;

    /// <summary>Upper limit for animations. Higher is smoother and uses more processor time.</summary>
    public int AnimationFps { get; init; } = 15;

    /// <summary>Time between sensor readings; reading graphics sensors is the main cost.</summary>
    public int SensorSeconds { get; init; } = 2;

    /// <summary>Picture quality sent to the screen. Lower sends faster.</summary>
    public int Quality { get; init; } = 85;

    /// <summary>Degrees the picture is turned before sending; 180 suits the tested cooler.</summary>
    public int Rotation { get; init; } = 180;

    public bool Fahrenheit { get; init; }

    /// <summary>Thresholds in degrees Celsius, whatever unit is displayed.</summary>
    public int WarmAt { get; init; } = 65;

    public int HotAt { get; init; } = 80;
    public string? GpuName { get; init; }
    public bool ScreenOffOnExit { get; init; }
    public ScreenDesign Design { get; init; } = new();

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CoolerLCD", "settings.json");

    /// <summary>A copy with every value inside its allowed range.</summary>
    public AppSettings Normalized()
    {
        int warm = Math.Clamp(WarmAt, MinThreshold, MaxThreshold - 1);
        return this with
        {
            Brightness = Math.Clamp(Brightness, 0, 100),
            FramesPerSecond = Math.Clamp(FramesPerSecond, 1, MaxFramesPerSecond),
            AnimationFps = Math.Clamp(AnimationFps, 1, MaxAnimationFps),
            SensorSeconds = Math.Clamp(SensorSeconds, 1, MaxSensorSeconds),
            Quality = Math.Clamp(Quality, 40, 95),
            Rotation = Rotation is 0 or 90 or 180 or 270 ? Rotation : 180,
            WarmAt = warm,
            HotAt = Math.Clamp(HotAt, warm + 1, MaxThreshold),
            Design = (Design ?? new ScreenDesign()).Normalized(),
        };
    }

    /// <summary>Loads settings; a missing or damaged file gives the defaults.</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > MaxFileBytes)
                return new AppSettings();
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject root)
                return new AppSettings();
            var loaded = root.Deserialize<AppSettings>(Json) ?? new AppSettings();
            if (!root.ContainsKey(nameof(Design)))
                loaded = loaded with { Design = FromFirstVersion(root) };
            return loaded.Normalized();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or FormatException)
        {
            return new AppSettings();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, Json));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Settings from before layouts could be edited had two fixed readings.</summary>
    private static ScreenDesign FromFirstVersion(JsonObject root)
    {
        SensorSource Source(string key, SensorSource fallback) =>
            root[key] is JsonValue value && value.TryGetValue(out string? name)
                && Enum.TryParse(name, out SensorSource source)
                ? source
                : fallback;

        var showLoad = root["ShowLoad"] is not JsonValue load || !load.TryGetValue(out bool shown) || shown;
        var image = root["BackgroundImage"] is JsonValue picture && picture.TryGetValue(out string? file)
            ? file
            : null;
        return new ScreenDesign
        {
            Image = image,
            Dim = 60,
            Elements = Presets.Classic(
                Source("Top", SensorSource.Cpu), Source("Bottom", SensorSource.Gpu), showLoad),
        };
    }
}
