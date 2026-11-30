using LibreHardwareMonitor.Hardware;

namespace CoolerLcd.Core;

/// <summary>
/// Sensors read through LibreHardwareMonitor (Intel and AMD processors; NVIDIA,
/// AMD and Intel graphics). CPU temperature needs the PawnIO driver and
/// administrator rights; the other readings do not.
/// </summary>
/// <remarks>Use from one thread only.</remarks>
public sealed class HardwareSensors : ISensorSource
{
    private readonly Computer _computer;
    private readonly IHardware? _cpu;
    private readonly IHardware[] _gpus;

    /// <param name="graphics">False to read the processor only.</param>
    public HardwareSensors(bool graphics = true)
    {
        _computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = graphics };
        _computer.Open();
        _cpu = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        _gpus = _computer.Hardware
            .Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
            .OrderBy(Rank)
            .ToArray();
        GpuNames = _gpus.Select(g => g.Name).Distinct().ToArray();
    }

    public IReadOnlyList<string> GpuNames { get; }

    public SensorSnapshot Read(string? preferredGpu)
    {
        var gpu = _gpus.FirstOrDefault(g => g.Name == preferredGpu) ?? _gpus.FirstOrDefault();
        return new SensorSnapshot(
            _cpu is null ? null : Reading(_cpu, SensorChoice.CpuTemperature, SensorChoice.CpuLoad),
            gpu is null ? null : Reading(gpu, SensorChoice.GpuTemperature, SensorChoice.GpuLoad),
            SystemState.MemoryLoad());
    }

    public void Dispose() => _computer.Close();

    /// <summary>Lower is more likely to be the graphics card the user cares about.</summary>
    private static int Rank(IHardware gpu) => gpu.HardwareType switch
    {
        HardwareType.GpuNvidia => 0,
        HardwareType.GpuAmd when gpu.Name.Contains(" RX ") => 1,
        HardwareType.GpuIntel when gpu.Name.Contains("Arc") => 2,
        HardwareType.GpuAmd => 3,
        _ => 4,
    };

    private static DeviceReading Reading(
        IHardware hardware,
        Func<IReadOnlyList<(string, float?)>, float?> temperature,
        Func<IReadOnlyList<(string, float?)>, float?> load)
    {
        hardware.Update();
        // Only current values are shown. By default the library keeps a day of
        // history for every sensor, which makes memory use grow.
        foreach (var sensor in hardware.Sensors)
        {
            if (sensor.ValuesTimeWindow != TimeSpan.Zero)
            {
                sensor.ValuesTimeWindow = TimeSpan.Zero;
                sensor.ClearValues();
            }
        }
        return new DeviceReading(hardware.Name,
            temperature(Values(hardware, SensorType.Temperature)),
            load(Values(hardware, SensorType.Load)));
    }

    private static List<(string, float?)> Values(IHardware hardware, SensorType type) =>
        hardware.Sensors.Where(s => s.SensorType == type).Select(s => (s.Name, s.Value)).ToList();
}
