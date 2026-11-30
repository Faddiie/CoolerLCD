// dotnet run --project tests/CoolerLcd.Tests -- ui
// Operates the settings window's controls and checks what gets saved. Sends nothing.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using CoolerLcd.App;
using CoolerLcd.Core;

namespace CoolerLcd.Tests;

internal static class UiTests
{
    public static int Run() => InsideApplication(Operate);

    /// <summary>
    /// Runs inside a running WPF application, as the real app does. Without
    /// that, the built-in theme can fail while styling controls.
    /// </summary>
    public static int InsideApplication(Func<int> body)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown, ThemeMode = ThemeMode.Dark };
        int result = 1;
        app.Startup += (_, _) =>
        {
            try
            {
                result = body();
            }
            finally
            {
                app.Shutdown();
            }
        };
        app.Run();
        return result;
    }

    private static int Operate()
    {
        var folder = Directory.CreateTempSubdirectory("coolerlcd-ui");
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            var hardware = ControllerHardware.Real with { OpenScreen = () => null, VendorAppRunning = () => false };
            using var controller = new ScreenController(new AppSettings(), hardware);
            var startup = new StartupEntry("CoolerLCD.exe", @"Software\CoolerLCD-snapshot");
            var window = new MainWindow(controller, new AppSettings(), path, startup);
            window.Show();
            controller.Start();
            Settle();

            T Find<T>(string name) => (T)window.FindName(name);
            void Press(string content)
            {
                var button = Buttons(window).First(b => b.Content as string == content);
                Check.True(button.IsEnabled, $"{content} enabled");
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Settle();
            }
            void Slide(string row, int value)
            {
                Find<SliderRow>(row).Children.OfType<Slider>().Single().Value = value;
                Settle();
            }
            AppSettings Saved()
            {
                window.SaveNow();
                return AppSettings.Load(path);
            }

            var list = Find<ListBox>("ElementList");
            int start = new ScreenDesign().Elements.Count;
            Check.Equal(start, list.Items.Count);

            Find<ComboBox>("AddBox").SelectedIndex = 3; // text
            Press("Add");
            Check.Equal(start + 1, list.Items.Count);
            Check.Equal(start, list.SelectedIndex);
            var text = Find<TextBox>("ElementText");
            text.Text = "Hello";
            Settle();
            Slide("XRow", 55);
            Slide("YRow", 200);
            Slide("SizeRow", 33);
            var element = Saved().Design.Elements[^1];
            Check.Equal(("Hello", 55, 200, 33), (element.Text, element.X, element.Y, element.Size));
            Check.Equal("Text: Hello", list.Items[^1] as string);
            Check.Equal(start, list.SelectedIndex);

            Press("Duplicate");
            Check.Equal(start + 2, Saved().Design.Elements.Count);
            Press("Send back");
            Check.Equal(start, list.SelectedIndex);
            Check.Equal(65, Saved().Design.Elements[start].X);
            Press("Remove");
            Check.Equal(start + 1, Saved().Design.Elements.Count);

            // Selecting another item must not copy values between items.
            var before = Saved().Design;
            for (int i = 0; i < list.Items.Count; i++)
            {
                list.SelectedIndex = i;
                Settle();
            }
            Check.Equal(before, Saved().Design);

            Slide("ZoomRow", 180);
            Slide("DimRow", 20);
            Slide("BrightnessRow", 35);
            Slide("WarmRow", 90); // pushes the hot threshold along
            Find<ComboBox>("UnitBox").SelectedIndex = 1;
            Settle();
            var saved = Saved();
            Check.Equal((180, 20, 35), (saved.Design.Zoom, saved.Design.Dim, saved.Brightness));
            Check.Equal((90, 91, true), (saved.WarmAt, saved.HotAt, saved.Fahrenheit));
            Check.Equal(before.Elements.Count, saved.Design.Elements.Count);

            var pictureOnly = Find<CheckBox>("PictureOnlyBox");
            pictureOnly.IsChecked = true;
            pictureOnly.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Settle();
            Check.True(Saved().Design.PictureOnly, "picture only");
            Check.Equal(before.Elements.Count, Saved().Design.Elements.Count); // items are kept

            (window.Left, window.Top, window.Width, window.Height) = (120, 90, 940, 640);
            Settle(1.0);
            window.Close(); // hides to the tray
            window.AllowClose();
            window.Close();
            var again = new MainWindow(controller, saved, path, startup);
            Check.Equal((120d, 90d, 940d, 640d), (again.Left, again.Top, again.Width, again.Height));
            again.AllowClose();
            again.Close();

            Console.WriteLine("ok    settings window: items, sliders, picture only and window place");
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine($"FAIL  settings window: {error}");
            return 1;
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static void Settle(double seconds = 0.15)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) => frame.Continue = false;
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Button button)
                yield return button;
            foreach (var nested in Buttons(child))
                yield return nested;
        }
    }
}
