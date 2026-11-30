using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace CoolerLcd.App;

/// <summary>A labelled whole-number slider.</summary>
public sealed class SliderRow : DockPanel
{
    private readonly TextBlock _label = new() { Width = 130, VerticalAlignment = VerticalAlignment.Center };

    private readonly TextBlock _value = new()
    {
        Width = 54,
        TextAlignment = TextAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private readonly Slider _slider = new()
    {
        IsSnapToTickEnabled = true,
        TickFrequency = 1,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private string _suffix = "";
    private bool _setting;

    public SliderRow()
    {
        Margin = new Thickness(0, 3, 0, 3);
        SetDock(_value, Dock.Right);
        Children.Add(_label);
        Children.Add(_value);
        Children.Add(_slider);
        _slider.ValueChanged += (_, _) =>
        {
            ShowValue();
            if (!_setting)
                Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Raised when the user moves the slider.</summary>
    public event EventHandler? Changed;

    public string Label
    {
        get => _label.Text;
        set => _label.Text = value;
    }

    public string Suffix
    {
        get => _suffix;
        set
        {
            _suffix = value;
            ShowValue();
        }
    }

    public double Minimum
    {
        get => _slider.Minimum;
        set => _slider.Minimum = value;
    }

    public double Maximum
    {
        get => _slider.Maximum;
        set => _slider.Maximum = value;
    }

    public int Value
    {
        get => (int)Math.Round(_slider.Value);
        set
        {
            _setting = true;
            _slider.Value = value;
            _setting = false;
            ShowValue();
        }
    }

    private void ShowValue() => _value.Text = $"{Value}{_suffix}";
}

/// <summary>A button showing a color, which opens the Windows color picker.</summary>
public sealed class ColorButton : Button
{
    private static readonly int[] CustomColors = new int[16];

    private readonly Border _swatch = new()
    {
        Width = 34,
        Height = 16,
        CornerRadius = new CornerRadius(3),
        BorderBrush = Brushes.Gray,
        BorderThickness = new Thickness(1),
    };

    private readonly TextBlock _code = new() { Margin = new Thickness(8, 0, 0, 0), Width = 62 };
    private string _hex = "#FFFFFF";

    public ColorButton()
    {
        SetResourceReference(StyleProperty, typeof(Button)); // look like the other buttons
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(_swatch);
        panel.Children.Add(_code);
        Content = panel;
        HorizontalAlignment = HorizontalAlignment.Left;
        Show();
    }

    public event EventHandler? Changed;

    /// <summary>"#RRGGBB".</summary>
    public string Hex
    {
        get => _hex;
        set
        {
            _hex = value;
            Show();
        }
    }

    protected override void OnClick()
    {
        base.OnClick();
        var current = (Color)ColorConverter.ConvertFromString(_hex);
        using var dialog = new Forms.ColorDialog
        {
            FullOpen = true,
            Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B),
            CustomColors = CustomColors,
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK)
            return;
        Array.Copy(dialog.CustomColors, CustomColors, Math.Min(CustomColors.Length, dialog.CustomColors.Length));
        Hex = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Show()
    {
        _swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_hex));
        _code.Text = _hex;
    }
}
