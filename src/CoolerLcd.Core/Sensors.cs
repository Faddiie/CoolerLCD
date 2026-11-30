namespace CoolerLcd.Core;

/// <summary>Readings of one processor. Temperatures are degrees Celsius.</summary>
public sealed record DeviceReading(string Name, float? Temperature, float? Load);

/// <param name="MemoryLoad">Share of system memory in use, in percent.</param>
public sealed record SensorSnapshot(DeviceReading? Cpu, DeviceReading? Gpu, float? MemoryLoad = null);

public interface ISensorSource : IDisposable
{
    IReadOnlyList<string> GpuNames { get; }

    /// <summary>Whether the CoolerLCD sensor service is answering.</summary>
    bool ServiceConnected => false;

    /// <param name="preferredGpu">A name from GpuNames, or null to choose automatically.</param>
    SensorSnapshot Read(string? preferredGpu);
}

/// <summary>Chooses the right sensor from the many a processor reports.</summary>
public static class SensorChoice
{
    private static readonly string[] CpuTemperatures =
        ["Core (Tctl/Tdie)", "CPU Package", "Core (Tdie)", "Core (Tctl)", "Core Average"];

    private static readonly string[] CpuLoads = ["CPU Total"];
    private static readonly string[] GpuTemperatures = ["GPU Core", "GPU Hot Spot"];
    private static readonly string[] GpuLoads = ["GPU Core", "D3D 3D"];

    public static float? CpuTemperature(IReadOnlyList<(string Name, float? Value)> sensors) =>
        Temperature(sensors, CpuTemperatures);

    public static float? GpuTemperature(IReadOnlyList<(string Name, float? Value)> sensors) =>
        Temperature(sensors, GpuTemperatures);

    public static float? CpuLoad(IReadOnlyList<(string Name, float? Value)> sensors) => Load(sensors, CpuLoads);

    public static float? GpuLoad(IReadOnlyList<(string Name, float? Value)> sensors) => Load(sensors, GpuLoads);

    private static float? Temperature(IReadOnlyList<(string Name, float? Value)> sensors, string[] preferred)
    {
        // Without the right access a sensor reads 0, which is not a real temperature.
        static bool Plausible(float? v) => v is > 0 and < 150;

        foreach (var name in preferred)
        {
            var match = sensors.FirstOrDefault(s => s.Name == name && Plausible(s.Value));
            if (match.Name is not null)
                return match.Value;
        }
        return sensors.FirstOrDefault(s => Plausible(s.Value) && !s.Name.Contains("Distance")).Value;
    }

    private static float? Load(IReadOnlyList<(string Name, float? Value)> sensors, string[] preferred)
    {
        foreach (var name in preferred)
        {
            var match = sensors.FirstOrDefault(s => s.Name == name && s.Value is >= 0);
            if (match.Name is not null)
                return Math.Min(match.Value!.Value, 100);
        }
        return null;
    }
}
