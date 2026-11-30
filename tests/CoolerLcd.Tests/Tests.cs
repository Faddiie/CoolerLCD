using System.IO;
using System.Security.Principal;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CoolerLcd.Core;
using Microsoft.Win32;

namespace CoolerLcd.Tests;

internal static partial class Tests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("image header matches the vendor layout", ImageHeader);
        yield return ("image rejects bad input", ImageRejects);
        yield return ("commands match the vendor bytes", Commands);
        yield return ("reports are full size, zero padded", Reports);
        yield return ("CPU sensor preference and fallback", SensorPreference);
        yield return ("settings are clamped", SettingsClamp);
        yield return ("settings survive saving and damage", SettingsFiles);
        yield return ("settings from the first version are carried over", SettingsMigration);
        yield return ("layouts are cleaned up on loading", DesignClamp);
        yield return ("content: thresholds, units, memory and missing readings", Content);
        yield return ("every ready-made layout renders", PresetsRender);
        yield return ("rendered JPEG is baseline and small enough", Jpeg);
        yield return ("rotation turns the picture", Rotation);
        yield return ("picture sizing, zoom and movement", PicturePlacement);
        yield return ("picture only hides readings and dimming", PictureOnly);
        yield return ("items can be picked on the preview", HitTesting);
        yield return ("animated GIF frames are composed and timed", GifAnimation);
        yield return ("bad background is reported, not fatal", BadBackground);
        yield return ("window place is remembered and kept on screen", Placement);
        yield return ("controller plays animations", ControllerAnimates);
        yield return ("controller leaves sensors alone for pictures", ControllerPictureOnly);
        yield return ("advice offers the right fix", Advice);
        yield return ("pipe messages are validated", PipeMessages);
        yield return ("only system or administrators are trusted", PipeTrust);
        yield return ("pipe delivers readings and rejects impostors", PipeDelivers);
        yield return ("service fills in a missing CPU temperature", ServiceFillsIn);
        yield return ("start with Windows can be switched", Startup);
        yield return ("service installs only under Program Files", ProtectedFolders);
        yield return ("driver script runs only from a protected folder", DriverScript);
        yield return ("controller wakes, dims, then draws", ControllerOrder);
        yield return ("controller yields to the vendor app", ControllerYields);
        yield return ("controller sends nothing when paused", ControllerPaused);
        yield return ("controller reconnects after a failure", ControllerReconnects);
        yield return ("controller can switch the screen off on exit", ControllerScreenOff);
    }

    private static void ImageHeader()
    {
        var jpeg = FakeJpeg(5000);
        var stream = LcdProtocol.Image(jpeg);
        Check.Bytes("CRT\0\0DRA\0\0"u8.ToArray(), stream[..10]);
        Check.Equal(5032, stream[10] << 8 | stream[11]);
        Check.Equal(0xB1, stream[12]);
        Check.True(stream[13..32].All(b => b == 0), "header tail is zero");
        Check.Bytes(jpeg, stream[32..]);
    }

    private static void ImageRejects()
    {
        Check.Throws<ArgumentException>(() => LcdProtocol.Image("PNG"u8));
        LcdProtocol.Image(FakeJpeg(LcdProtocol.MaxJpegSize));
        Check.Throws<ArgumentException>(() => LcdProtocol.Image(FakeJpeg(LcdProtocol.MaxJpegSize + 1)));
    }

    private static void Commands()
    {
        Check.Bytes("CRT\0\0DIS\0\0\u0001"u8.ToArray(), LcdProtocol.Wake());
        Check.Bytes("CRT\0\0HAN\0\0\u0001"u8.ToArray(), LcdProtocol.ScreenOff());
        Check.Bytes("CRT\0\0LIG\0\0d"u8.ToArray(), LcdProtocol.Brightness(100));
        Check.Throws<ArgumentOutOfRangeException>(() => LcdProtocol.Brightness(101));
        Check.Throws<ArgumentOutOfRangeException>(() => LcdProtocol.Brightness(-1));
    }

    private static void Reports()
    {
        foreach (int size in new[] { 1, 1023, 1024, 1025, 5000 })
        {
            var data = Enumerable.Range(0, size).Select(i => (byte)(i % 251 + 1)).ToArray();
            var reports = LcdProtocol.Reports(data);
            Check.Equal((size + 1023) / 1024, reports.Count);
            Check.True(reports.All(r => r.Length == 1025 && r[0] == 0), "size and report ID");
            var joined = reports.SelectMany(r => r[1..]).ToArray();
            Check.Bytes(data, joined[..size]);
            Check.True(joined[size..].All(b => b == 0), "padding");
        }
    }

    private static void SensorPreference()
    {
        Check.Equal(52f, SensorChoice.CpuTemperature([("CCD1 (Tdie)", 60f), ("Core (Tctl/Tdie)", 52f)]));
        Check.Equal(61f, SensorChoice.CpuTemperature([("Core Max", 70f), ("CPU Package", 61f)]));
        Check.Equal(44f, SensorChoice.CpuTemperature([("Core (Tctl/Tdie)", 0f), ("Something", 44f)]));
        Check.Equal(null, SensorChoice.CpuTemperature([("Core (Tctl/Tdie)", 0f), ("CPU Package", null)]));
        Check.Equal(null, SensorChoice.CpuTemperature([("Core #1 Distance to TjMax", 40f)]));
        Check.Equal(100f, SensorChoice.CpuLoad([("CPU Core #1", 3f), ("CPU Total", 100.4f)]));
        Check.Equal(null, SensorChoice.GpuLoad([("GPU Memory", 40f)]));
    }

    private static void Advice()
    {
        ControllerUpdate Update(float? cpu, bool service = false) => new(null, ScreenState.Showing,
            new SensorSnapshot(new DeviceReading("c", cpu, 1), null), [], null, service);

        Check.True(StatusAdvice.For(Update(null), false).OfferDriver, "driver first");
        Check.True(StatusAdvice.For(Update(null), true).CpuHelp!.Contains("installer"), "then the service");
        Check.True(StatusAdvice.For(Update(null, true), true).CpuHelp is not null, "explains");
        Check.Equal(null, StatusAdvice.For(Update(50), false).CpuHelp);
    }

    private static void PipeMessages()
    {
        var line = SensorPipe.Encode(52.5f);
        Check.Equal((byte)'\n', line[^1]);
        Check.Equal(52.5f, SensorPipe.Decode(line.AsSpan(0, line.Length - 1)));
        Check.Equal(null, SensorPipe.Decode(SensorPipe.Encode(null).AsSpan()[..^1]));
        Check.Equal(null, SensorPipe.Decode(SensorPipe.Encode(float.NaN).AsSpan()[..^1]));
        foreach (var bad in new[] { "", "x", "[]", "null", "{\"cpuTemperature\":900}", "{\"cpuTemperature\":\"1\"}x" })
            Check.Equal(null, SensorPipe.Decode(System.Text.Encoding.UTF8.GetBytes(bad)));
    }

    private static void PipeTrust()
    {
        static SecurityIdentifier Sid(WellKnownSidType type) => new(type, null);
        Check.True(SensorPipe.IsTrustedOwner(Sid(WellKnownSidType.LocalSystemSid)), "system");
        Check.True(SensorPipe.IsTrustedOwner(Sid(WellKnownSidType.BuiltinAdministratorsSid)), "administrators");
        Check.True(!SensorPipe.IsTrustedOwner(Sid(WellKnownSidType.BuiltinUsersSid)), "users");
        Check.True(!SensorPipe.IsTrustedOwner(null), "unknown");
    }

    private static void PipeDelivers()
    {
        var name = "CoolerLCD.Test." + Guid.NewGuid().ToString("N");
        using var identity = WindowsIdentity.GetCurrent();
        int reads = 0;
        using var stop = new CancellationTokenSource();
        var server = new SensorPipeServer(() => { Interlocked.Increment(ref reads); return 47.5f; },
            name, TimeSpan.FromMilliseconds(50));
        var running = Task.Run(() => server.RunAsync(stop.Token));
        try
        {
            Thread.Sleep(300);
            Check.Equal(0, reads); // no listener, no hardware access

            // Two listeners at once; the test server is owned by whoever runs the tests.
            bool Mine(SecurityIdentifier? owner) =>
                owner is not null && (owner == identity.Owner || owner == identity.User);
            using var first = new SensorPipeClient(name, Mine);
            using var second = new SensorPipeClient(name, Mine);
            Wait(() => first.Temperature == 47.5f && second.Temperature == 47.5f, "both receive");
            Check.True(first.Connected, "connected");

            if (!SystemState.IsAdministrator())
            {
                using var strict = new SensorPipeClient(name);
                Thread.Sleep(500);
                Check.True(!strict.Connected && strict.Temperature is null, "ordinary program is not trusted");
            }

            stop.Cancel();
            Check.True(running.Wait(3000), "server stops");
            Wait(() => !first.Connected && first.Temperature is null, "listener notices");
        }
        finally
        {
            stop.Cancel();
        }
    }

    private static void ServiceFillsIn()
    {
        var local = new Fixed(new SensorSnapshot(new DeviceReading("cpu", null, 5), null));
        var feed = new Feed { Temperature = 61, Connected = true };
        using var sensors = new ServiceBackedSensors(local, () => feed);
        Check.Equal(61f, sensors.Read(null).Cpu!.Temperature);
        Check.True(sensors.ServiceConnected, "connected");

        int connects = 0;
        var direct = new Fixed(Snapshot(50, 40));
        using var own = new ServiceBackedSensors(direct, () => { connects++; return feed; });
        Check.Equal(50f, own.Read(null).Cpu!.Temperature);
        Check.Equal(0, connects); // not needed when the app can read it itself
    }

    private static void Startup()
    {
        const string key = @"Software\CoolerLCD-test";
        try
        {
            var entry = new StartupEntry(@"C:\Program Files\X\a b.exe", key);
            Check.True(!entry.IsEnabled, "off at first");
            entry.Set(true);
            Check.True(entry.IsEnabled, "on");
            using (var opened = Registry.CurrentUser.OpenSubKey(key))
                Check.Equal("\"C:\\Program Files\\X\\a b.exe\" --minimized", opened!.GetValue("CoolerLCD") as string);
            Check.True(!new StartupEntry(@"C:\elsewhere.exe", key).IsEnabled, "another copy is not this one");
            entry.Set(false);
            entry.Set(false);
            Check.True(!entry.IsEnabled, "off again");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(key, false);
        }
    }

    private static void ProtectedFolders()
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Check.True(InstallLocation.IsProtected(Path.Combine(programs, "CoolerLCD", "a.exe")), "program files");
        Check.True(!InstallLocation.IsProtected(@"C:\CoolerLCD\a.exe"), "root folder");
        Check.True(!InstallLocation.IsProtected(programs + "Evil\\a.exe"), "look-alike");
        Check.True(!InstallLocation.IsProtected(Path.Combine(programs, "..", "a.exe")), "escape");
    }

    private static void DriverScript()
    {
        var folder = Directory.CreateTempSubdirectory("coolerlcd-test");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, DriverSetup.ScriptName), "");
            // A temporary folder can be changed by any program, so it is refused.
            Check.Equal(null, DriverSetup.FindScript(folder.FullName));
        }
        finally
        {
            folder.Delete(true);
        }
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Check.Equal(null, DriverSetup.FindScript(Path.Combine(programs, "no-such-folder")));
        var start = DriverSetup.StartInfo(@"C:\Program Files\A B\install-driver.ps1");
        Check.Equal("runas", start.Verb);
        Check.True(start.Arguments.EndsWith("-File \"C:\\Program Files\\A B\\install-driver.ps1\""), "quoted");
        Check.True(start.FileName.StartsWith(Environment.SystemDirectory), "system PowerShell");
    }

    private static void Wait(Func<bool> condition, string what, int milliseconds = 8000)
    {
        var until = Environment.TickCount64 + milliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 > until)
                throw new TimeoutException(what);
            Thread.Sleep(20);
        }
    }

    private sealed class Fixed(SensorSnapshot snapshot) : ISensorSource
    {
        public IReadOnlyList<string> GpuNames => [];

        public SensorSnapshot Read(string? preferredGpu) => snapshot;

        public void Dispose()
        {
        }
    }

    private sealed class Feed : ICpuTemperatureFeed
    {
        public bool Connected { get; set; }
        public float? Temperature { get; set; }

        public void Dispose()
        {
        }
    }

    private static void ControllerOrder()
    {
        var rig = new Rig();
        using (var controller = rig.Start(new AppSettings { Brightness = 70, FramesPerSecond = 10 }))
        {
            rig.WaitFor(() => rig.Names().Count(n => n == "DRA") >= 2);
            controller.Apply(new AppSettings { Brightness = 20, FramesPerSecond = 10 });
            rig.WaitFor(() => rig.Names().Count(n => n == "LIG") == 2);
        }
        var names = rig.Names();
        Check.Equal("DIS,LIG,DRA", string.Join(",", names.Take(3)));
        Check.True(!names.Contains("HAN"), "screen left on by default");
    }

    private static void ControllerYields()
    {
        var rig = new Rig { VendorRunning = true };
        using var controller = rig.Start(new AppSettings());
        rig.WaitFor(() => rig.Last?.Screen == ScreenState.VendorAppRunning && rig.Last.Preview is not null);
        Thread.Sleep(300);
        Check.Equal(0, rig.Names().Count);
    }

    private static void ControllerPaused()
    {
        var rig = new Rig();
        using var controller = rig.Start(new AppSettings(), paused: true);
        rig.WaitFor(() => rig.Last?.Screen == ScreenState.Paused);
        Thread.Sleep(300);
        Check.Equal(0, rig.Names().Count);
        controller.Paused = false;
        rig.WaitFor(() => rig.Names().Contains("DRA"));
    }

    private static void ControllerReconnects()
    {
        var rig = new Rig { FailOnSend = 3 };
        using var controller = rig.Start(new AppSettings { FramesPerSecond = 10 });
        rig.WaitFor(() => rig.Opened >= 2 && rig.Names().Count(n => n == "DRA") >= 1, 8000);
        Check.Equal("DIS,LIG,DIS,LIG,DRA", string.Join(",", rig.Names().Take(5)));
    }

    private static void ControllerScreenOff()
    {
        var rig = new Rig();
        using (rig.Start(new AppSettings { ScreenOffOnExit = true }))
            rig.WaitFor(() => rig.Names().Contains("DRA"));
        Check.Equal("HAN", rig.Names()[^1]);
    }

    private static SensorSnapshot Snapshot(float cpu, float gpu) =>
        new(new DeviceReading("cpu", cpu, 12), new DeviceReading("gpu", gpu, 3));

    private static byte[] FakeJpeg(int size)
    {
        var data = new byte[size];
        Array.Fill(data, (byte)0x5A);
        data[0] = 0xFF;
        data[1] = 0xD8;
        return data;
    }

    private static List<byte> Markers(byte[] jpeg)
    {
        var markers = new List<byte>();
        int i = 2;
        while (i + 3 < jpeg.Length && jpeg[i] == 0xFF && jpeg[i + 1] != 0xDA)
        {
            markers.Add(jpeg[i + 1]);
            i += 2 + (jpeg[i + 2] << 8 | jpeg[i + 3]);
        }
        return markers;
    }

    private static int Red(byte[] jpeg, int x, int y)
    {
        var decoded = BitmapDecoder.Create(
            new MemoryStream(jpeg), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var pixel = new byte[4];
        new FormatConvertedBitmap(decoded, PixelFormats.Bgr32, null, 0)
            .CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel[2];
    }

    /// <summary>A controller wired to pretend hardware.</summary>
    private sealed class Rig : ISensorSource, IScreen
    {
        private readonly List<byte[]> _sent = [];
        private int _attempts;

        public bool VendorRunning { get; init; }
        public int FailOnSend { get; init; }
        public int Reads { get; private set; }
        public int Opened { get; private set; }
        public ControllerUpdate? Last { get; private set; }
        public IReadOnlyList<string> GpuNames => ["gpu"];

        public ScreenController Start(AppSettings settings, bool paused = false)
        {
            var hardware = new ControllerHardware(() => this, () => { Opened++; return this; }, () => VendorRunning);
            var controller = new ScreenController(settings, hardware) { Paused = paused };
            controller.Updated += update => Last = update;
            controller.Start();
            return controller;
        }

        public List<string> Names()
        {
            lock (_sent)
                return _sent.Select(s => System.Text.Encoding.ASCII.GetString(s, 5, 3)).ToList();
        }

        public void WaitFor(Func<bool> condition, int milliseconds = 5000)
        {
            var until = Environment.TickCount64 + milliseconds;
            while (!condition())
            {
                if (Environment.TickCount64 > until)
                    throw new TimeoutException($"condition not met; sent {string.Join(",", Names())}");
                Thread.Sleep(20);
            }
        }

        public SensorSnapshot Read(string? preferredGpu)
        {
            Reads++;
            return Snapshot(50, 40);
        }

        public List<byte[]> Images()
        {
            lock (_sent)
                return _sent.Where(s => System.Text.Encoding.ASCII.GetString(s, 5, 3) == "DRA").ToList();
        }

        public void Send(byte[] stream)
        {
            lock (_sent)
            {
                if (++_attempts == FailOnSend)
                    throw new IOException("unplugged");
                _sent.Add(stream);
            }
        }

        public void Dispose()
        {
        }
    }
}

internal static class Check
{
    public static void True(bool condition, string what)
    {
        if (!condition)
            throw new InvalidOperationException($"expected: {what}");
    }

    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"expected {expected}, got {actual}");
    }

    public static void Bytes(byte[] expected, byte[] actual) =>
        True(expected.AsSpan().SequenceEqual(actual),
            $"bytes {Convert.ToHexString(expected.Take(32).ToArray())}, got {Convert.ToHexString(actual.Take(32).ToArray())}");

    public static void Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException($"expected {typeof(T).Name}");
    }
}
