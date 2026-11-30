using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CoolerLcd.Core;

namespace CoolerLcd.Tests;

internal static partial class Tests
{
    private static void SettingsClamp()
    {
        var s = new AppSettings
        {
            Brightness = 400, FramesPerSecond = 0, AnimationFps = 500, SensorSeconds = 99, Quality = 1,
            Rotation = 45, WarmAt = 500, HotAt = 1,
        }.Normalized();
        Check.Equal(100, s.Brightness);
        Check.Equal(1, s.FramesPerSecond);
        Check.Equal(30, s.AnimationFps);
        Check.Equal(10, s.SensorSeconds);
        Check.Equal(40, s.Quality);
        Check.Equal(180, s.Rotation);
        Check.Equal(109, s.WarmAt);
        Check.Equal(110, s.HotAt);
    }

    private static void SettingsFiles()
    {
        WithFolder(folder =>
        {
            var path = Path.Combine(folder, "sub", "settings.json");
            Check.Equal(new AppSettings(), AppSettings.Load(path));
            var saved = new AppSettings
            {
                Brightness = 33, GpuName = "Card", Fahrenheit = true,
                Design = new ScreenDesign
                {
                    PictureOnly = true, Image = @"C:\x.gif", Zoom = 150, CoolColor = "#112233",
                    Elements = [new ScreenElement { Kind = ElementKind.Clock, X = 7, Color = "#ABCDEF" }],
                },
            };
            saved.Save(path);
            saved.Save(path); // replacing an existing file works
            Check.Equal(saved, AppSettings.Load(path));

            var empty = new AppSettings { Design = new ScreenDesign { Elements = [] } };
            empty.Save(path);
            Check.Equal(0, AppSettings.Load(path).Design.Elements.Count); // emptied layouts stay empty

            foreach (var damaged in new[]
            {
                "", "{", "null", "[1]", "{\"Design\":{\"Fit\":\"Sideways\"}}", "{\"Brightness\":\"high\"}",
                new string(' ', 300_000),
            })
            {
                File.WriteAllText(path, damaged);
                Check.Equal(new AppSettings(), AppSettings.Load(path));
            }
            File.WriteAllText(path, "{\"Design\":{\"Elements\":[null,{\"X\":9999}],\"HotColor\":\"red\"}}");
            var repaired = AppSettings.Load(path).Design;
            Check.Equal(1, repaired.Elements.Count);
            Check.Equal(240, repaired.Elements[0].X);
            Check.Equal("#FF3C32", repaired.HotColor);
        });
    }

    private static void SettingsMigration()
    {
        WithFolder(folder =>
        {
            var path = Path.Combine(folder, "settings.json");
            File.WriteAllText(path, """
                { "Brightness": 100, "FramesPerSecond": 5, "Rotation": 180, "Top": "Gpu", "Bottom": "Cpu",
                  "Fahrenheit": false, "ShowLoad": false, "WarmAt": 60, "HotAt": 85,
                  "BackgroundImage": "C:\\Pictures\\tree.jpg", "GpuName": null, "ScreenOffOnExit": true }
                """);
            var loaded = AppSettings.Load(path);
            Check.Equal(100, loaded.Brightness);
            Check.Equal(60, loaded.WarmAt);
            Check.True(loaded.ScreenOffOnExit, "kept");
            Check.Equal(@"C:\Pictures\tree.jpg", loaded.Design.Image);
            var numbers = loaded.Design.Elements.Where(e => e.Kind == ElementKind.Value).ToList();
            Check.Equal(2, numbers.Count); // load stays hidden
            Check.Equal(SensorSource.Gpu, numbers[0].Source);
            Check.Equal(SensorSource.Cpu, numbers[1].Source);
        });
    }

    private static void DesignClamp()
    {
        var many = Enumerable.Repeat(new ScreenElement(), 90).ToArray();
        var design = new ScreenDesign { Elements = many, Zoom = 0, Dim = 500, OffsetX = -999 }.Normalized();
        Check.Equal(ScreenDesign.MaxElements, design.Elements.Count);
        Check.Equal(25, design.Zoom);
        Check.Equal(95, design.Dim);
        Check.Equal(-240, design.OffsetX);
        var element = new ScreenElement
        {
            Source = SensorSource.Memory, Metric = SensorMetric.Temperature, Size = 0, Sweep = 999,
            Color = "blue", Text = new string('a', 200),
        }.Normalized();
        Check.Equal(SensorMetric.Load, element.Metric);
        Check.Equal(1, element.Size);
        Check.Equal(360, element.Sweep);
        Check.Equal(null, element.Color);
        Check.Equal(60, element.Text.Length);
        Check.True(new ScreenDesign().UsesSensors, "readings by default");
        Check.True(!new ScreenDesign { PictureOnly = true }.UsesSensors, "picture only");
        Check.True(!new ScreenDesign { Elements = [new ScreenElement()] }.UsesSensors, "text only");
    }

    private static void Content()
    {
        ScreenElement Item(ElementKind kind, SensorSource source, SensorMetric metric, string text = "") =>
            new() { Kind = kind, Source = source, Metric = metric, Text = text };
        var settings = new AppSettings
        {
            Design = new ScreenDesign
            {
                Elements =
                [
                    Item(ElementKind.Value, SensorSource.Cpu, SensorMetric.Temperature),
                    Item(ElementKind.Gauge, SensorSource.Gpu, SensorMetric.Temperature),
                    Item(ElementKind.Value, SensorSource.Cpu, SensorMetric.Load, "load "),
                    Item(ElementKind.Bar, SensorSource.Memory, SensorMetric.Load),
                    Item(ElementKind.Clock, SensorSource.Cpu, SensorMetric.Load),
                ],
            },
        };
        var now = new DateTime(2026, 1, 2, 13, 5, 0);
        var content = FrameContent.From(settings, Snapshot(64.4f, 79.6f) with { MemoryLoad = 41 }, now);
        Check.Equal(new ElementContent("64°", 56, Heat.Cool), content[0]);
        Check.Equal(new ElementContent(null, 75, Heat.Hot), content[1]); // 79.6 rounds up to 80
        Check.Equal(new ElementContent("load 12%", 12, Heat.None), content[2]);
        Check.Equal(new ElementContent(null, 41, Heat.None), content[3]);
        Check.True(content[4].Text!.Contains("05"), "time");

        var fahrenheit = FrameContent.From(settings with { Fahrenheit = true }, Snapshot(100, 20), now);
        Check.Equal("212°", fahrenheit[0].Text);
        var missing = FrameContent.From(settings, null, now);
        Check.Equal(new ElementContent("--", 0, Heat.Unknown), missing[0]);
        Check.Equal("load --", missing[2].Text);
    }

    private static void PresetsRender()
    {
        var renderer = new DashboardRenderer();
        foreach (var (name, make) in Presets.All)
        {
            var settings = new AppSettings { Design = new ScreenDesign { Elements = make() } }.Normalized();
            Check.True(settings.Design.Elements.SequenceEqual(make()), $"{name} is within limits");
            var content = FrameContent.From(settings, Snapshot(55, 45), DateTime.Now);
            var picture = renderer.Draw(settings.Design, content, null);
            Check.Equal(240, picture.PixelWidth);
            foreach (var element in settings.Design.Elements.Select((e, i) => (e, i)))
                Check.True(!DashboardRenderer.Outline(settings.Design, element.e, content[element.i]).Bounds.IsEmpty,
                    $"{name} outline");
        }
    }

    private static void Jpeg()
    {
        var renderer = new DashboardRenderer();
        var settings = new AppSettings();
        var picture = renderer.Draw(settings.Design, FrameContent.From(settings, Snapshot(52, 38), DateTime.Now), null);
        Check.Equal(240, picture.PixelHeight);
        Check.True(picture.IsFrozen, "preview can cross threads");
        var jpeg = DashboardRenderer.EncodeJpeg(picture, 180);
        var markers = Markers(jpeg);
        Check.True(markers.Contains((byte)0xC0), "baseline frame");
        Check.True(!markers.Contains((byte)0xC2), "not progressive");
        Check.True(jpeg.Length < 40000, $"size {jpeg.Length}");

        var noise = new byte[240 * 240 * 4];
        new Random(1).NextBytes(noise);
        var detailed = BitmapSource.Create(240, 240, 96, 96, PixelFormats.Bgr32, null, noise, 960);
        Check.True(DashboardRenderer.EncodeJpeg(detailed, 0, 95).Length <= LcdProtocol.MaxJpegSize, "fits");
    }

    private static void Rotation()
    {
        var pixels = new byte[240 * 240 * 4];
        for (int y = 0; y < 60; y++)
            for (int x = 0; x < 240; x++)
                pixels[(y * 240 + x) * 4 + 2] = 255; // red band across the top
        var source = BitmapSource.Create(240, 240, 96, 96, PixelFormats.Bgr32, null, pixels, 240 * 4);
        Check.True(Red(DashboardRenderer.EncodeJpeg(source, 0), 120, 20) > 200, "unturned: top is red");
        var turned = DashboardRenderer.EncodeJpeg(source, 180);
        Check.True(Red(turned, 120, 220) > 200 && Red(turned, 120, 20) < 50, "turned: bottom is red");
    }

    private static void PicturePlacement()
    {
        var design = new ScreenDesign();
        Check.Equal(new Rect(-120, 0, 480, 240), DashboardRenderer.PictureArea(design, 400, 200));
        Check.Equal(new Rect(0, 60, 240, 120),
            DashboardRenderer.PictureArea(design with { Fit = ImageFit.Fit }, 400, 200));
        Check.Equal(new Rect(0, 0, 240, 240),
            DashboardRenderer.PictureArea(design with { Fit = ImageFit.Stretch }, 400, 200));
        Check.Equal(new Rect(-110, -140, 480, 480),
            DashboardRenderer.PictureArea(design with { Zoom = 200, OffsetX = 10, OffsetY = -20 }, 100, 100));
    }

    private static void PictureOnly()
    {
        var white = Solid(Colors.White);
        var settings = new AppSettings { Design = new ScreenDesign { Dim = 80 } };
        var content = FrameContent.From(settings, Snapshot(90, 90), DateTime.Now);
        var renderer = new DashboardRenderer();
        var dimmed = renderer.Draw(settings.Design, content, white);
        var plain = renderer.Draw(settings.Design with { PictureOnly = true }, content, white);
        Check.True(PixelRed(dimmed, 120, 90) < 120 || PixelRed(dimmed, 20, 120) < 120, "darkened");
        for (int x = 0; x < 240; x += 8)
            for (int y = 0; y < 240; y += 8)
                Check.Equal(255, PixelRed(plain, x, y)); // nothing drawn over the picture
    }

    private static void HitTesting()
    {
        var design = new ScreenDesign
        {
            Elements =
            [
                new ScreenElement { Kind = ElementKind.Gauge, Length = 100, Size = 10, Start = 180, Sweep = 180 },
                new ScreenElement { Kind = ElementKind.Bar, Y = 160, Length = 100, Size = 10 },
                new ScreenElement { Kind = ElementKind.Text, Text = "HELLO", Y = 160, Size = 30 },
            ],
        };
        var content = FrameContent.From(new AppSettings { Design = design }, null, DateTime.Now);
        Check.Equal(0, DashboardRenderer.HitTest(design, content, new Point(120, 20))); // top of the arc
        Check.Equal(-1, DashboardRenderer.HitTest(design, content, new Point(120, 220))); // arc doesn't go there
        Check.Equal(2, DashboardRenderer.HitTest(design, content, new Point(120, 160))); // topmost wins
        Check.Equal(1, DashboardRenderer.HitTest(design, content, new Point(72, 160))); // bar beside the text
        Check.Equal(-1, DashboardRenderer.HitTest(design, content, new Point(120, 90)));
    }

    private static void GifAnimation()
    {
        WithFolder(folder =>
        {
            var path = Path.Combine(folder, "a.gif");
            // 4x4: all red; then one blue pixel drawn on top; then a green one, with different times.
            File.WriteAllBytes(path, Gif(4, 4,
                (0, 0, 4, 4, 1, 100, 1),
                (1, 1, 1, 1, 2, 50, 2), // cleared after showing
                (2, 2, 1, 1, 3, 0, 1)));
            var animation = Background.Load(path);
            Check.Equal(3, animation.Frames.Count);
            Check.True(animation.IsAnimated, "animated");
            Check.Equal((255, 0, 0), Pixel(animation.Frames[0], 1, 1));
            Check.Equal((0, 0, 255), Pixel(animation.Frames[1], 1, 1));
            Check.Equal((255, 0, 0), Pixel(animation.Frames[1], 0, 0)); // earlier picture remains
            Check.Equal((0, 255, 0), Pixel(animation.Frames[2], 2, 2));
            Check.Equal(0, AlphaAt(animation.Frames[2], 1, 1)); // the cleared spot is transparent
            Check.Equal((0, 100L), animation.FrameAt(0) is var a ? (a.Index, a.MillisecondsLeft) : default);
            Check.Equal(1, animation.FrameAt(100).Index);
            Check.Equal(2, animation.FrameAt(150).Index); // a time of 0 counts as 100 ms
            Check.Equal(2, animation.FrameAt(249).Index);
            Check.Equal(0, animation.FrameAt(250).Index);

            var still = Path.Combine(folder, "b.png");
            SavePng(still, Solid(Colors.Red));
            var picture = Background.Load(still);
            Check.True(!picture.IsAnimated && picture.Frames[0].IsFrozen, "still");
            Check.Equal(240, picture.Frames[0].PixelWidth); // small pictures are not enlarged

            var large = Path.Combine(folder, "c.png");
            SavePng(large, BitmapSource.Create(1200, 960, 96, 96, PixelFormats.Bgr32, null,
                new byte[1200 * 960 * 4], 4800));
            Check.Equal(480, Background.Load(large).Frames[0].PixelHeight); // large ones are reduced
        });
    }

    private static void BadBackground()
    {
        WithFolder(folder =>
        {
            var file = Path.Combine(folder, "broken.gif");
            File.WriteAllText(file, "not a picture");
            Check.Throws<IOException>(() => Background.Load(file));
            Check.Throws<IOException>(() => Background.Load(Path.Combine(folder, "missing.png")));

            var rig = new Rig();
            using var controller = rig.Start(new AppSettings { Design = new ScreenDesign { Image = file } });
            rig.WaitFor(() => rig.Last?.Problem is not null && rig.Images().Count > 0);
        });
    }

    private static void Placement()
    {
        var work = new Rect(0, 0, 1920, 1040);
        var desktop = new Rect(0, 0, 3840, 1080);
        var preferred = new Size(1100, 760);
        Check.Equal(new WindowPlacement(410, 140, 1100, 760, false),
            WindowPlacement.Fit(null, preferred, work, desktop));
        var second = new WindowPlacement(2000, 50, 900, 700, true);
        Check.Equal(second, WindowPlacement.Fit(second, preferred, work, desktop)); // other screen is fine
        var lost = new WindowPlacement(9000, 9000, 900, 700, false);
        Check.Equal(new WindowPlacement(510, 170, 900, 700, false),
            WindowPlacement.Fit(lost, preferred, work, desktop));
        var small = WindowPlacement.Fit(null, preferred, new Rect(0, 0, 800, 600), new Rect(0, 0, 800, 600));
        Check.Equal(new WindowPlacement(0, 0, 800, 600, false), small);

        WithFolder(folder =>
        {
            var path = Path.Combine(folder, "window.json");
            Check.Equal(null, WindowPlacement.Load(path));
            second.Save(path);
            Check.Equal(second, WindowPlacement.Load(path));
            File.WriteAllText(path, "{\"Width\":-1}");
            Check.Equal(null, WindowPlacement.Load(path));
        });
    }

    private static void ControllerAnimates()
    {
        WithFolder(folder =>
        {
            var path = Path.Combine(folder, "a.gif");
            File.WriteAllBytes(path, Gif(4, 4, (0, 0, 4, 4, 1, 80, 1), (0, 0, 4, 4, 2, 80, 1)));
            var settings = new AppSettings
            {
                FramesPerSecond = 1, AnimationFps = 30,
                Design = new ScreenDesign { Image = path, PictureOnly = true },
            };
            var rig = new Rig();
            using var controller = rig.Start(settings);
            controller.PreviewWanted = false; // animation continues while the window is hidden
            rig.WaitFor(() => rig.Images().Count >= 8, 4000);
            var images = rig.Images();
            Check.Equal(2, images.Select(Convert.ToHexString).Distinct().Count());
            for (int i = 1; i < 6; i++)
                Check.True(!images[i].SequenceEqual(images[i - 1]), "frames alternate");
        });
    }

    private static void ControllerPictureOnly()
    {
        var rig = new Rig();
        var settings = new AppSettings { FramesPerSecond = 10, Design = new ScreenDesign { PictureOnly = true } };
        using var controller = rig.Start(settings);
        rig.WaitFor(() => rig.Images().Count >= 3);
        Check.Equal(0, rig.Reads);
        Check.Equal(null, rig.Last!.Readings);
        controller.Apply(settings with { Design = new ScreenDesign() });
        rig.WaitFor(() => rig.Reads > 0);
        var before = rig.Images()[0];
        rig.WaitFor(() => !rig.Images()[^1].SequenceEqual(before));
    }

    private static void WithFolder(Action<string> test)
    {
        var folder = Directory.CreateTempSubdirectory("coolerlcd-test");
        try
        {
            test(folder.FullName);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static BitmapSource Solid(Color color)
    {
        var pixels = new int[240 * 240];
        Array.Fill(pixels, (color.A << 24) | (color.R << 16) | (color.G << 8) | color.B);
        return BitmapSource.Create(240, 240, 96, 96, PixelFormats.Bgra32, null, pixels, 960);
    }

    private static void SavePng(string path, BitmapSource picture)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static int Argb(BitmapSource picture, int x, int y)
    {
        var pixel = new int[1];
        new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0)
            .CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel[0];
    }

    private static int PixelRed(BitmapSource picture, int x, int y) => (Argb(picture, x, y) >> 16) & 255;

    private static int AlphaAt(BitmapSource picture, int x, int y) => Argb(picture, x, y) >>> 24;

    private static (int R, int G, int B) Pixel(BitmapSource picture, int x, int y)
    {
        int value = Argb(picture, x, y);
        return ((value >> 16) & 255, (value >> 8) & 255, value & 255);
    }

    /// <summary>A small GIF. Colors: 1 red, 2 blue, 3 green. Times are in milliseconds.</summary>
    private static byte[] Gif(
        int width, int height,
        params (int Left, int Top, int Width, int Height, int Color, int Delay, int Disposal)[] frames)
    {
        var data = new List<byte>("GIF89a"u8.ToArray());
        void Word(int value) => data.AddRange([(byte)value, (byte)(value >> 8)]);
        Word(width);
        Word(height);
        data.AddRange([0x91, 0, 0]); // four-color table
        data.AddRange([0, 0, 0, 255, 0, 0, 0, 0, 255, 0, 255, 0]);
        foreach (var frame in frames)
        {
            data.AddRange([0x21, 0xF9, 4, (byte)(frame.Disposal << 2)]);
            Word(frame.Delay / 10);
            data.AddRange([0, 0, 0x2C]);
            Word(frame.Left);
            Word(frame.Top);
            Word(frame.Width);
            Word(frame.Height);
            data.Add(0);

            // LZW with a clear code before every pixel, so all codes stay 3 bits wide.
            var packed = new List<byte>();
            int bits = 0, held = 0;
            void Code(int code)
            {
                held |= code << bits;
                bits += 3;
                while (bits >= 8)
                {
                    packed.Add((byte)held);
                    held >>= 8;
                    bits -= 8;
                }
            }
            for (int i = 0; i < frame.Width * frame.Height; i++)
            {
                Code(4);
                Code(frame.Color);
            }
            Code(5);
            if (bits > 0)
                packed.Add((byte)held);
            data.Add(2);
            data.Add((byte)packed.Count);
            data.AddRange(packed);
            data.Add(0);
        }
        data.Add(0x3B);
        return data.ToArray();
    }
}
