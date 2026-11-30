// dotnet run --project tests/CoolerLcd.Tests                        run the tests
// dotnet run --project tests/CoolerLcd.Tests -- probe                read this PC's hardware; sends nothing
// dotnet run --project tests/CoolerLcd.Tests -- snapshot window.png  picture of the settings window; sends nothing
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CoolerLcd.Core;

namespace CoolerLcd.Tests;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => args switch
    {
        [] => RunTests(),
        ["probe"] => Probe(),
        ["bench"] => Bench(),
        ["snapshot", var path] => Snapshot(path),
        ["play", var image, var seconds, var limit] => Play(image, int.Parse(seconds), int.Parse(limit)),
        ["ui"] => UiTests.Run(),
        _ => Usage(),
    };

    /// <summary>CPU time and handle growth of each repeated step. Sends nothing.</summary>
    private static int Bench()
    {
        const int Runs = 200;
        var process = System.Diagnostics.Process.GetCurrentProcess();
        void Measure(string name, Action step)
        {
            step(); // leave one-time setup out
            GC.Collect();
            GC.WaitForPendingFinalizers();
            process.Refresh();
            int handles = process.HandleCount;
            long memory = process.PrivateMemorySize64;
            var cpu = process.TotalProcessorTime;
            for (int i = 0; i < Runs; i++)
                step();
            process.Refresh();
            double each = (process.TotalProcessorTime - cpu).TotalMilliseconds / Runs;
            int grew = process.HandleCount - handles;
            long megabytes = (process.PrivateMemorySize64 - memory) >> 20;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            process.Refresh();
            Console.WriteLine($"{name,-22} {each,7:F2} ms CPU per run | handles +{grew}, " +
                $"+{process.HandleCount - handles} after cleanup | memory +{megabytes} MB, " +
                $"+{(process.PrivateMemorySize64 - memory) >> 20} MB after cleanup");
        }

        using var sensors = new HardwareSensors();
        var renderer = new DashboardRenderer();
        int step = 0;
        Measure("read sensors", () => sensors.Read(null));

        var computer = new LibreHardwareMonitor.Hardware.Computer { IsCpuEnabled = true, IsGpuEnabled = true };
        computer.Open();
        foreach (var hardware in computer.Hardware)
            Measure($"update {hardware.HardwareType}", hardware.Update);
        computer.Close();
        Measure("draw and compress", () =>
        {
            var snapshot = new SensorSnapshot(new DeviceReading("c", 40 + step++ % 50, 12), null);
            var settings = new AppSettings();
            var content = FrameContent.From(settings, snapshot, DateTime.Now);
            var picture = renderer.Draw(settings.Design, content, null);
            LcdProtocol.Image(DashboardRenderer.EncodeJpeg(picture, 180));
        });
        Measure("check vendor app", () => SystemState.IsVendorAppRunning());
        Measure("check driver", () => SystemState.IsDriverInstalled());
        var stream = new byte[14000];
        Measure("split into reports", () => LcdProtocol.Reports(stream));
        return 0;
    }

    /// <summary>
    /// Shows a picture on the real screen with readings over it and reports how
    /// fast frames went out. Close CoolerLCD and the ID-COOLING app first.
    /// </summary>
    private static int Play(string image, int seconds, int limit)
    {
        var background = Background.Load(image);
        int cycle = 0;
        if (background.IsAnimated)
        {
            for (long at = 0; ;)
            {
                var (index, left) = background.FrameAt(at);
                at += left;
                cycle = (int)at;
                if (index == background.Frames.Count - 1)
                    break;
            }
        }
        Console.WriteLine($"{background.Frames.Count} frames, one round takes {cycle} ms");
        foreach (bool readings in new[] { false, true })
        {
            int images = 0;
            long bytes = 0;
            double milliseconds = 0;
            Func<IScreen?> counting = () => UsbScreen.TryOpen() is { } real
                ? new Counting(real, (size, took) => { images++; bytes += size; milliseconds += took; })
                : null;
            var hardware = ControllerHardware.Real with { OpenScreen = counting };
            var settings = new AppSettings
            {
                AnimationFps = limit,
                Design = new ScreenDesign { Image = image, PictureOnly = !readings },
            };
            var process = System.Diagnostics.Process.GetCurrentProcess();
            using var controller = new ScreenController(settings, hardware) { PreviewWanted = false };
            ControllerUpdate? last = null;
            controller.Updated += update => last = update;
            controller.Start();
            Thread.Sleep(3000);
            var cpu = process.TotalProcessorTime;
            int sent = images;
            long sentBytes = bytes;
            double sentTime = milliseconds;
            Thread.Sleep(seconds * 1000);
            process.Refresh();
            double used = (process.TotalProcessorTime - cpu).TotalMilliseconds / (seconds * 10.0);
            int count = images - sent;
            Console.WriteLine($"{(readings ? "with readings" : "picture only "),-14} limit {limit}: " +
                $"{count / (double)seconds:F1} frames per second, {(bytes - sentBytes) / Math.Max(count, 1) / 1024.0:F1} " +
                $"KB each, {(milliseconds - sentTime) / Math.Max(count, 1):F0} ms to send one, " +
                $"{used:F2}% of one core, state {last?.Screen} {last?.Problem}");
        }
        return 0;
    }

    private sealed class NoScreen : IScreen
    {
        public void Send(byte[] stream)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class Counting(IScreen inner, Action<int, double> sentImage) : IScreen
    {
        public void Send(byte[] stream)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            inner.Send(stream);
            if (stream.Length > 11 && stream[5] == (byte)'D' && stream[6] == (byte)'R')
                sentImage(stream.Length, timer.Elapsed.TotalMilliseconds);
        }

        public void Dispose() => inner.Dispose();
    }

    private static int Usage()
    {
        Console.WriteLine("Arguments: none, 'probe', 'bench', 'snapshot <file.png>' or 'play <picture> <seconds> <fps>'.");
        return 2;
    }

    private static int RunTests()
    {
        int failed = 0, total = 0;
        foreach (var (name, run) in Tests.All())
        {
            total++;
            try
            {
                run();
                Console.WriteLine($"ok    {name}");
            }
            catch (Exception error)
            {
                failed++;
                Console.WriteLine($"FAIL  {name}: {error.Message}");
            }
        }
        Console.WriteLine($"{total - failed} of {total} tests passed.");
        return failed == 0 ? 0 : 1;
    }

    private static int Probe()
    {
        var screens = HidEnumerator.Find(LcdProtocol.VendorId, LcdProtocol.ProductId);
        Console.WriteLine($"Screens found: {screens.Count}" +
            string.Concat(screens.Select(s => $" (report size {s.OutputReportLength})")));
        Console.WriteLine($"Administrator: {SystemState.IsAdministrator()}, " +
            $"driver installed: {SystemState.IsDriverInstalled()}, " +
            $"vendor app running: {SystemState.IsVendorAppRunning()}");
        using var sensors = new HardwareSensors();
        Console.WriteLine($"Graphics: {string.Join(" | ", sensors.GpuNames)}");
        for (int i = 0; i < 3; i++)
        {
            var reading = sensors.Read(null);
            Console.WriteLine($"CPU {reading.Cpu}");
            Console.WriteLine($"GPU {reading.Gpu}");
            Thread.Sleep(1000);
        }
        return 0;
    }

    private static int Snapshot(string path) => UiTests.InsideApplication(() => Capture(path));

    private static int Capture(string path)
    {
        // A stand-in screen, so the picture shows the normal state without touching hardware.
        var hardware = ControllerHardware.Real with
        {
            OpenScreen = () => new NoScreen(),
            VendorAppRunning = () => false,
        };
        using var controller = new ScreenController(new AppSettings(), hardware);
        var folder = Directory.CreateTempSubdirectory("coolerlcd-snapshot");
        var settingsPath = Path.Combine(folder.FullName, "settings.json");
        var startup = new StartupEntry("CoolerLCD.exe", @"Software\CoolerLCD-snapshot");
        var window = new CoolerLcd.App.MainWindow(controller, new AppSettings(), settingsPath, startup);
        window.Show();
        controller.Start();
        Pump(5);
        ((System.Windows.Controls.ListBox)window.FindName("ElementList")).SelectedIndex = 4;

        var content = (System.Windows.Controls.Grid)window.Content;
        var tabs = content.Children.OfType<System.Windows.Controls.TabControl>().Single();
        for (int tab = 0; tab < tabs.Items.Count; tab++)
        {
            tabs.SelectedIndex = tab;
            Pump(1);
            var picture = new RenderTargetBitmap(
                (int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            picture.Render(content);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(picture));
            var name = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,
                $"{Path.GetFileNameWithoutExtension(path)}-{tab}.png");
            using (var file = File.Create(name))
                encoder.Save(file);
            Console.WriteLine($"Saved {name} ({picture.PixelWidth}x{picture.PixelHeight})");
        }
        window.AllowClose();
        window.Close();
        folder.Delete(true);
        return 0;
    }

    private static void Pump(double seconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) => frame.Continue = false;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }
}
