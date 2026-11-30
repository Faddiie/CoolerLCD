// The layout editor: the list of items, their properties, and dragging on the preview.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoolerLcd.Core;

namespace CoolerLcd.App;

public partial class MainWindow
{
    private const int NotDragging = -2;
    private const int DraggingPicture = -1;

    private int _dragging = NotDragging;
    private Point _dragFrom;
    private int _dragX, _dragY;

    private static string Describe(ScreenElement element)
    {
        var source = element.Source switch
        {
            SensorSource.Cpu => "CPU",
            SensorSource.Gpu => "GPU",
            _ => "RAM",
        };
        var reading = $"{source} {(element.Metric == SensorMetric.Temperature ? "temperature" : "load")}";
        return element.Kind switch
        {
            ElementKind.Value => $"Number: {reading}",
            ElementKind.Gauge => $"Arc: {reading}",
            ElementKind.Bar => $"Bar: {reading}",
            ElementKind.Text => $"Text: {element.Text}",
            ElementKind.Clock => "Clock",
            ElementKind.Date => "Date",
            _ => "Line",
        };
    }

    private void RefreshElementList(int select)
    {
        var wasLoading = _loading;
        _loading = true;
        ElementList.Items.Clear();
        foreach (var element in Design.Elements)
            ElementList.Items.Add(Describe(element));
        ElementList.SelectedIndex = Math.Min(select, ElementList.Items.Count - 1);
        _loading = wasLoading;
        ShowElement();
    }

    /// <summary>Copies the selected item into its controls.</summary>
    private void ShowElement()
    {
        int index = Selected;
        bool any = index >= 0 && index < Design.Elements.Count;
        ElementPanel.Visibility = Visible(any);
        DuplicateButton.IsEnabled = any && Design.Elements.Count < ScreenDesign.MaxElements;
        RemoveButton.IsEnabled = any;
        BackButton.IsEnabled = any && index > 0;
        ForwardButton.IsEnabled = any && index < Design.Elements.Count - 1;
        ShowSelection();
        if (!any)
            return;

        var element = Design.Elements[index];
        var kind = element.Kind;
        bool text = kind is ElementKind.Value or ElementKind.Text or ElementKind.Clock or ElementKind.Date;
        var wasLoading = _loading;
        _loading = true;
        SourceRow.Visibility = Visible(element.ShowsReading);
        MetricRow.Visibility = Visible(element.ShowsReading);
        Select(SourceBox, element.Source);
        Select(MetricBox, element.Metric);
        MetricBox.IsEnabled = element.Source != SensorSource.Memory;
        TextRow.Visibility = Visible(kind is ElementKind.Value or ElementKind.Text);
        TextLabel.Text = kind == ElementKind.Value ? "Text before it" : "Text";
        if (ElementText.Text != element.Text)
            ElementText.Text = element.Text;
        XRow.Value = element.X;
        YRow.Value = element.Y;
        SizeRow.Label = text ? "Text size" : "Thickness";
        SizeRow.Value = element.Size;
        LengthRow.Visibility = Visible(kind is ElementKind.Gauge or ElementKind.Bar or ElementKind.Line);
        LengthRow.Label = kind == ElementKind.Gauge ? "Radius" : "Width";
        LengthRow.Value = element.Length;
        StartRow.Visibility = SweepRow.Visibility = Visible(kind == ElementKind.Gauge);
        StartRow.Value = element.Start;
        SweepRow.Value = element.Sweep;
        BoldBox.Visibility = Visible(text);
        BoldBox.IsChecked = element.Bold;
        AutoColorBox.IsChecked = element.Color is null;
        ElementColor.Hex = element.Color ?? "#FFFFFF";
        _loading = wasLoading;
    }

    private void ShowSelection()
    {
        int index = ElementList.SelectedIndex;
        Selection.Data = !Design.PictureOnly && index >= 0 && index < Design.Elements.Count && index < _content.Count
            ? DashboardRenderer.Outline(Design, Design.Elements[index], _content[index])
            : null;
    }

    private void ElementSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
            ShowElement();
    }

    private void ElementChoiceChanged(object sender, SelectionChangedEventArgs e) => ReadElement();

    private void ElementClicked(object sender, RoutedEventArgs e) => ReadElement();

    private void ElementTextChanged(object sender, TextChangedEventArgs e) => ReadElement();

    private void ReadElement()
    {
        int index = Selected;
        if (_loading || index < 0 || index >= Design.Elements.Count)
            return;
        var old = Design.Elements[index];
        Replace(index, old with
        {
            Source = Chosen(SourceBox, old.Source),
            Metric = Chosen(MetricBox, old.Metric),
            Text = ElementText.Text,
            X = XRow.Value,
            Y = YRow.Value,
            Size = SizeRow.Value,
            Length = LengthRow.Value,
            Start = StartRow.Value,
            Sweep = SweepRow.Value,
            Bold = BoldBox.IsChecked == true,
            Color = AutoColorBox.IsChecked == true ? null : ElementColor.Hex,
        });
    }

    private void Replace(int index, ScreenElement element)
    {
        var elements = Design.Elements.ToList();
        elements[index] = element.Normalized();
        SetElements(elements, index);
    }

    private void SetElements(IReadOnlyList<ScreenElement> elements, int select)
    {
        // Editing a hidden layout would be confusing, so show it again.
        Change(_settings with { Design = Design with { Elements = elements, PictureOnly = false } });
        bool sameList = ElementList.Items.Count == Design.Elements.Count && ElementList.SelectedIndex == select
            && Design.Elements.Select(Describe).SequenceEqual(ElementList.Items.OfType<string>());
        if (sameList)
            ShowElement();
        else
            RefreshElementList(select);
    }

    private void ApplyPreset(object sender, RoutedEventArgs e)
    {
        if (PresetBox.SelectedItem is not Choice<Func<IReadOnlyList<ScreenElement>>> preset)
            return;
        if (Design.Elements.Count > 0 && !Confirm($"Replace the current items with \"{preset.Label}\"?"))
            return;
        SetElements(preset.Value(), -1);
    }

    private void AddElement(object sender, RoutedEventArgs e)
    {
        if (Design.Elements.Count >= ScreenDesign.MaxElements)
        {
            ShowProblem($"A layout can hold at most {ScreenDesign.MaxElements} items.");
            return;
        }
        var kind = Chosen(AddBox, ElementKind.Value);
        var element = kind switch
        {
            ElementKind.Value => new ScreenElement { Kind = kind, Size = 40 },
            ElementKind.Gauge => new ScreenElement { Kind = kind, Size = 10, Length = 105 },
            ElementKind.Bar => new ScreenElement { Kind = kind, Size = 10, Length = 130 },
            ElementKind.Line => new ScreenElement { Kind = kind, Size = 2, Length = 120 },
            ElementKind.Text => new ScreenElement { Kind = kind, Text = "Text" },
            _ => new ScreenElement { Kind = kind, Size = 32 },
        };
        SetElements([.. Design.Elements, element], Design.Elements.Count);
    }

    private void DuplicateElement(object sender, RoutedEventArgs e)
    {
        if (Selected < 0 || Design.Elements.Count >= ScreenDesign.MaxElements)
            return;
        var source = Design.Elements[Selected];
        var copy = source with { X = Math.Min(source.X + 10, 240), Y = Math.Min(source.Y + 10, 240) };
        SetElements([.. Design.Elements, copy], Design.Elements.Count);
    }

    private void RemoveElement(object sender, RoutedEventArgs e)
    {
        int index = Selected;
        if (index < 0)
            return;
        var elements = Design.Elements.ToList();
        elements.RemoveAt(index);
        SetElements(elements, Math.Min(index, elements.Count - 1));
    }

    private void SendBack(object sender, RoutedEventArgs e) => Move(-1);

    private void BringForward(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int step)
    {
        int index = Selected, target = index + step;
        if (index < 0 || target < 0 || target >= Design.Elements.Count)
            return;
        var elements = Design.Elements.ToList();
        (elements[index], elements[target]) = (elements[target], elements[index]);
        SetElements(elements, target);
    }

    private void StageDown(object sender, MouseButtonEventArgs e)
    {
        _dragFrom = e.GetPosition(Stage);
        int hit = Design.PictureOnly ? -1 : DashboardRenderer.HitTest(Design, _content, _dragFrom);
        // Large arcs are easy to hit by accident, so keep dragging a selected item if it is under the pointer.
        if (Selected >= 0 && Selected < _content.Count && !Design.PictureOnly
            && DashboardRenderer.Outline(Design, Design.Elements[Selected], _content[Selected])
                .FillContains(_dragFrom))
            hit = Selected;
        if (!Design.PictureOnly)
            ElementList.SelectedIndex = hit;
        if (hit >= 0)
            (_dragging, _dragX, _dragY) = (hit, Design.Elements[hit].X, Design.Elements[hit].Y);
        else if (Design.Image is not null)
            (_dragging, _dragX, _dragY) = (DraggingPicture, Design.OffsetX, Design.OffsetY);
        else
            return;
        Stage.CaptureMouse();
    }

    private void StageMove(object sender, MouseEventArgs e)
    {
        if (_dragging == NotDragging || e.LeftButton != MouseButtonState.Pressed)
            return;
        var moved = e.GetPosition(Stage) - _dragFrom;
        int x = _dragX + (int)Math.Round(moved.X), y = _dragY + (int)Math.Round(moved.Y);
        if (_dragging == DraggingPicture)
        {
            if (x != Design.OffsetX || y != Design.OffsetY)
                Change(_settings with { Design = Design with { OffsetX = x, OffsetY = y } });
        }
        else if (_dragging < Design.Elements.Count)
        {
            var element = Design.Elements[_dragging];
            var next = (element with { X = x, Y = y }).Normalized();
            if (next != element)
                Replace(_dragging, next);
        }
    }

    private void StageUp(object sender, MouseButtonEventArgs e) => Stage.ReleaseMouseCapture();

    private void StageLost(object sender, MouseEventArgs e) => _dragging = NotDragging;
}
