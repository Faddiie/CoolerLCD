using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CoolerLcd.Core;
using Microsoft.Win32;

namespace CoolerLcd.App;

public partial class MainWindow : Window
{
    private const string Automatic = "Automatic";

    private sealed record Choice<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly ScreenController _controller;
    private readonly string _settingsPath;
    private readonly string _placementPath;
    private readonly DispatcherTimer _saveTimer;
    private readonly StartupEntry _startup;
    private readonly string? _driverScript = DriverSetup.FindScript(AppContext.BaseDirectory);
    private AppSettings _settings;
    private IReadOnlyList<string> _gpuNames = [];
    private IReadOnlyList<ElementContent> _content = [];
    private SensorSnapshot? _readings;
    private ControllerUpdate? _status;
    private bool _loading;
    private bool _unsaved;
    private bool _allowClose;
    private bool _shown;

    public MainWindow(ScreenController controller, AppSettings settings, string settingsPath, StartupEntry startup)
    {
        _controller = controller;
        _startup = startup;
        _settings = settings.Normalized();
        _settingsPath = settingsPath;
        _placementPath = Path.Combine(Path.GetDirectoryName(settingsPath)!, "window.json");
        _loading = true; // the XAML raises change events while it is being built
        InitializeComponent();

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => SaveNow();

        FillChoices();
        ListGraphicsCards();
        foreach (var row in new[]
        {
            ZoomRow, OffsetXRow, OffsetYRow, DimRow, AnimationRow, WarmRow, HotRow, BrightnessRow, QualityRow,
            FpsRow, SensorRow,
        })
            row.Changed += (sender, _) => ReadControls(sender!);
        foreach (var button in new[] { BackgroundColorButton, CoolButton, WarmButton, HotButton, TrackButton })
            button.Changed += (sender, _) => ReadControls(sender!);
        foreach (var row in new[] { XRow, YRow, SizeRow, LengthRow, StartRow, SweepRow })
            row.Changed += (_, _) => ReadElement();
        ElementColor.Changed += (_, _) =>
        {
            AutoColorBox.IsChecked = false;
            ReadElement();
        };

        RestorePlacement();
        _content = FrameContent.From(_settings, null, DateTime.Now);
        ShowSettings();
        RefreshElementList(-1);
        StartupBox.IsChecked = startup.IsEnabled;
        DriverButton.Content = _driverScript is null ? "Open the driver website" : "Install the driver";

        SizeChanged += (_, _) => ScheduleSave();
        LocationChanged += (_, _) => ScheduleSave();
        IsVisibleChanged += (_, _) => WatchPreview();
        StateChanged += (_, _) => WatchPreview();
        ContentRendered += (_, _) => _shown = true;
        controller.Updated += update => Dispatcher.BeginInvoke(() => ShowUpdate(update));
    }

    public event Action<bool>? PausedChanged;
    public event Action? HiddenToTray;

    private ScreenDesign Design => _settings.Design;

    private int Selected => ElementList.SelectedIndex;

    public void Reveal()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    public void AllowClose() => _allowClose = true;

    public void TogglePause()
    {
        _controller.Paused = !_controller.Paused;
        PauseButton.Content = _controller.Paused ? "Resume" : "Pause";
        PausedChanged?.Invoke(_controller.Paused);
    }

    public void SaveNow()
    {
        _saveTimer.Stop();
        try
        {
            SavePlacement();
            if (!_unsaved)
                return;
            _settings.Save(_settingsPath);
            _unsaved = false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ShowProblem($"Settings could not be saved: {error.Message}");
        }
    }

    /// <summary>Closing the window leaves the app running in the tray.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            SaveNow();
            Hide();
            HiddenToTray?.Invoke();
        }
        base.OnClosing(e);
    }

    private void RestorePlacement()
    {
        var desktop = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var place = WindowPlacement.Fit(WindowPlacement.Load(_placementPath), new Size(Width, Height),
            SystemParameters.WorkArea, desktop);
        WindowStartupLocation = WindowStartupLocation.Manual;
        MinWidth = Math.Min(MinWidth, place.Width);
        MinHeight = Math.Min(MinHeight, place.Height);
        (Left, Top, Width, Height) = (place.Left, place.Top, place.Width, place.Height);
        if (place.Maximized)
            WindowState = WindowState.Maximized;
    }

    private void SavePlacement()
    {
        if (!_shown)
            return; // never displayed, so there is nothing new to remember
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (bounds.IsEmpty || bounds.Width <= 0)
            return;
        new WindowPlacement(bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            WindowState == WindowState.Maximized).Save(_placementPath);
    }

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void WatchPreview() =>
        _controller.PreviewWanted = IsVisible && WindowState != WindowState.Minimized;

    private void ShowUpdate(ControllerUpdate update)
    {
        if (update.Preview is not null)
            Preview.Source = update.Preview;
        // Animations report many times a second; the rest changes rarely.
        var status = update with { Preview = null };
        if (status == _status)
            return;
        _status = status;

        _readings = update.Readings;
        _content = FrameContent.From(_settings, _readings, DateTime.Now);
        ShowSelection();

        var advice = StatusAdvice.For(update, SystemState.IsDriverInstalled());
        ScreenStatus.Text = advice.Screen;
        CpuHelp.Text = advice.CpuHelp ?? "";
        CpuHelp.Visibility = Visible(advice.CpuHelp is not null);
        DriverButton.Visibility = Visible(advice.OfferDriver);
        ShowProblem(update.Problem);

        if (!update.GpuNames.SequenceEqual(_gpuNames) && update.GpuNames.Count > 0)
        {
            _gpuNames = update.GpuNames;
            ListGraphicsCards();
            ShowSettings();
        }
    }

    private void ShowProblem(string? problem)
    {
        Problem.Text = problem ?? "";
        Problem.Visibility = Visible(problem is not null);
    }

    private static Visibility Visible(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void FillChoices()
    {
        PresetBox.ItemsSource = Presets.All
            .Select(p => new Choice<Func<IReadOnlyList<ScreenElement>>>(p.Make, p.Name)).ToArray();
        PresetBox.SelectedIndex = 0;
        AddBox.ItemsSource = new Choice<ElementKind>[]
        {
            new(ElementKind.Value, "Number"), new(ElementKind.Gauge, "Arc gauge"),
            new(ElementKind.Bar, "Bar gauge"), new(ElementKind.Text, "Text"),
            new(ElementKind.Clock, "Clock"), new(ElementKind.Date, "Date"), new(ElementKind.Line, "Line"),
        };
        AddBox.SelectedIndex = 0;
        SourceBox.ItemsSource = new Choice<SensorSource>[]
        {
            new(SensorSource.Cpu, "CPU"), new(SensorSource.Gpu, "GPU"), new(SensorSource.Memory, "Memory (RAM)"),
        };
        MetricBox.ItemsSource = new Choice<SensorMetric>[]
        {
            new(SensorMetric.Temperature, "Temperature"), new(SensorMetric.Load, "Load"),
        };
        FitBox.ItemsSource = new Choice<ImageFit>[]
        {
            new(ImageFit.Fill, "Fill the screen"), new(ImageFit.Fit, "Show all of it"),
            new(ImageFit.Stretch, "Stretch"),
        };
        UnitBox.ItemsSource = new Choice<bool>[] { new(false, "Celsius"), new(true, "Fahrenheit") };
        RotationBox.ItemsSource = new Choice<int>[]
        {
            new(0, "0°"), new(90, "90°"), new(180, "180° (tested cooler)"), new(270, "270°"),
        };
        var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Append(Design.Font).Distinct().Order();
        FontBox.ItemsSource = fonts.Select(f => new Choice<string>(f, f)).ToArray();
    }

    private void ListGraphicsCards()
    {
        var gpus = new List<Choice<string?>> { new(null, Automatic) };
        gpus.AddRange(_gpuNames.Select(name => new Choice<string?>(name, name)));
        // Keep a saved card listed even before the sensors have reported it.
        if (_settings.GpuName is { } saved && !_gpuNames.Contains(saved))
            gpus.Add(new(saved, saved));
        var wasLoading = _loading;
        _loading = true;
        GpuBox.ItemsSource = gpus;
        _loading = wasLoading;
    }

    /// <summary>Copies the settings into the controls.</summary>
    private void ShowSettings()
    {
        _loading = true;
        PictureOnlyBox.IsChecked = Design.PictureOnly;
        BackgroundName.Text = Design.Image is { } image ? Path.GetFileName(image) : "None";
        Select(FitBox, Design.Fit);
        ZoomRow.Value = Design.Zoom;
        OffsetXRow.Value = Design.OffsetX;
        OffsetYRow.Value = Design.OffsetY;
        DimRow.Value = Design.Dim;
        AnimationRow.Value = _settings.AnimationFps;
        BackgroundColorButton.Hex = Design.BackgroundColor;

        Select(FontBox, Design.Font);
        Select(UnitBox, _settings.Fahrenheit);
        CoolButton.Hex = Design.CoolColor;
        WarmButton.Hex = Design.WarmColor;
        HotButton.Hex = Design.HotColor;
        TrackButton.Hex = Design.TrackColor;
        WarmRow.Value = _settings.WarmAt;
        HotRow.Value = _settings.HotAt;

        BrightnessRow.Value = _settings.Brightness;
        Select(RotationBox, _settings.Rotation);
        QualityRow.Value = _settings.Quality;
        FpsRow.Value = _settings.FramesPerSecond;
        ScreenOffBox.IsChecked = _settings.ScreenOffOnExit;
        Select(GpuBox, _settings.GpuName);
        SensorRow.Value = _settings.SensorSeconds;
        _loading = false;
    }

    private static void Select<T>(ComboBox box, T value) =>
        box.SelectedItem = box.Items.OfType<Choice<T>>()
            .FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, value));

    private static T Chosen<T>(ComboBox box, T fallback) =>
        box.SelectedItem is Choice<T> choice ? choice.Value : fallback;

    private void ControlChanged(object sender, SelectionChangedEventArgs e) => ReadControls(sender);

    private void ControlClicked(object sender, RoutedEventArgs e) => ReadControls(sender);

    private void ReadControls(object changed)
    {
        if (_loading)
            return;
        int warm = WarmRow.Value, hot = HotRow.Value;
        // Moving one threshold past the other pushes the other along.
        if (hot <= warm)
        {
            if (ReferenceEquals(changed, HotRow))
                warm = hot - 1;
            else
                hot = warm + 1;
        }
        Change(_settings with
        {
            Brightness = BrightnessRow.Value,
            FramesPerSecond = FpsRow.Value,
            AnimationFps = AnimationRow.Value,
            SensorSeconds = SensorRow.Value,
            Quality = QualityRow.Value,
            Rotation = Chosen(RotationBox, _settings.Rotation),
            Fahrenheit = Chosen(UnitBox, _settings.Fahrenheit),
            WarmAt = warm,
            HotAt = hot,
            GpuName = Chosen(GpuBox, _settings.GpuName),
            ScreenOffOnExit = ScreenOffBox.IsChecked == true,
            Design = Design with
            {
                PictureOnly = PictureOnlyBox.IsChecked == true,
                Fit = Chosen(FitBox, Design.Fit),
                Zoom = ZoomRow.Value,
                OffsetX = OffsetXRow.Value,
                OffsetY = OffsetYRow.Value,
                Dim = DimRow.Value,
                BackgroundColor = BackgroundColorButton.Hex,
                Font = Chosen(FontBox, Design.Font),
                CoolColor = CoolButton.Hex,
                WarmColor = WarmButton.Hex,
                HotColor = HotButton.Hex,
                TrackColor = TrackButton.Hex,
            },
        });
    }

    private void Change(AppSettings changed)
    {
        _settings = changed.Normalized();
        ShowSettings();
        // Update the editor at once; the preview follows with the next frame.
        _content = FrameContent.From(_settings, _readings, DateTime.Now);
        ShowSelection();
        _controller.Apply(_settings);
        _unsaved = true;
        ScheduleSave();
    }

    private void ChooseBackground(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a picture or animated GIF",
            Filter = "Pictures and GIFs|*.png;*.jpg;*.jpeg;*.bmp;*.gif",
        };
        if (dialog.ShowDialog(this) == true)
            Change(_settings with
            {
                Design = Design with { Image = dialog.FileName, Zoom = 100, OffsetX = 0, OffsetY = 0 },
            });
    }

    private void ClearBackground(object sender, RoutedEventArgs e) =>
        Change(_settings with { Design = Design with { Image = null } });

    private void CentrePicture(object sender, RoutedEventArgs e) =>
        Change(_settings with { Design = Design with { Zoom = 100, OffsetX = 0, OffsetY = 0 } });

    private void RestoreDefaults(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Restore every setting and the layout to the defaults?"))
            return;
        Change(new AppSettings());
        RefreshElementList(-1);
    }

    private bool Confirm(string question) => MessageBox.Show(
        this, question, "CoolerLCD", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private void PauseClicked(object sender, RoutedEventArgs e) => TogglePause();

    private void StartupClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            _startup.Set(StartupBox.IsChecked == true);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException
            or System.Security.SecurityException)
        {
            ShowProblem($"Could not change the startup setting: {error.Message}");
        }
        StartupBox.IsChecked = _startup.IsEnabled;
    }

    private void DriverClicked(object sender, RoutedEventArgs e)
    {
        if (_driverScript is null)
        {
            OpenDriverWebsite();
            return;
        }
        if (!Confirm("This downloads the PawnIO driver by namazso (pawnio.eu) from github.com, checks it and " +
            "installs it. Windows will ask for administrator approval. Continue?"))
            return;
        try
        {
            Process.Start(DriverSetup.StartInfo(_driverScript))?.Dispose();
        }
        catch (Win32Exception)
        {
            ShowProblem("The driver was not installed because administrator approval was not given.");
        }
    }

    private void OpenDriverWebsite()
    {
        try
        {
            Process.Start(new ProcessStartInfo(SystemState.DriverWebsite) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception)
        {
            ShowProblem($"Open {SystemState.DriverWebsite} in your browser.");
        }
    }
}
