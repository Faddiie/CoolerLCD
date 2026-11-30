using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CoolerLcd.Core;

/// <summary>Draws the round 240x240 screen. Use from one STA thread only.</summary>
public sealed class DashboardRenderer
{
    private const int Size = LcdProtocol.ScreenSize;

    private static readonly Color Unknown = Color.FromRgb(150, 162, 185);

    // Reused for every frame so that drawing doesn't pile up native memory.
    private readonly RenderTargetBitmap _target = new(Size, Size, 96, 96, PixelFormats.Pbgra32);

    /// <summary>The picture as it should look on the cooler (upright, frozen).</summary>
    public BitmapSource Draw(ScreenDesign design, IReadOnlyList<ElementContent> content, BitmapSource? picture)
    {
        var visual = new DrawingVisual();
        using (var canvas = visual.RenderOpen())
        {
            var screen = new Rect(0, 0, Size, Size);
            canvas.DrawRectangle(Brush(design.BackgroundColor), null, screen);
            if (picture is not null)
            {
                canvas.PushClip(new RectangleGeometry(screen));
                canvas.DrawImage(picture, PictureArea(design, picture.PixelWidth, picture.PixelHeight));
                canvas.Pop();
                if (!design.PictureOnly && design.Dim > 0)
                {
                    var shade = Brush(design.BackgroundColor).Clone();
                    shade.Opacity = design.Dim / 100.0;
                    canvas.DrawRectangle(shade, null, screen);
                }
            }
            if (!design.PictureOnly)
            {
                for (int i = 0; i < design.Elements.Count && i < content.Count; i++)
                    DrawElement(canvas, design, design.Elements[i], content[i]);
            }
        }
        _target.Clear();
        _target.Render(visual);
        var copy = new WriteableBitmap(_target);
        copy.Freeze();
        return copy;
    }

    /// <summary>Turns the picture to suit the cooler and compresses it.</summary>
    public static byte[] EncodeJpeg(BitmapSource upright, int rotation, int quality = 85)
    {
        BitmapSource picture = rotation == 0 ? upright : new TransformedBitmap(upright, new RotateTransform(rotation));
        var opaque = new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0);
        while (true)
        {
            var encoder = new JpegBitmapEncoder { QualityLevel = quality };
            encoder.Frames.Add(BitmapFrame.Create(opaque));
            using var output = new MemoryStream();
            encoder.Save(output);
            if (output.Length <= LcdProtocol.MaxJpegSize || quality <= 10)
                return output.ToArray();
            quality -= 10; // very detailed pictures can exceed what the screen takes
        }
    }

    /// <summary>Where the background picture lands on the screen.</summary>
    public static Rect PictureArea(ScreenDesign design, int pixelWidth, int pixelHeight)
    {
        double across = Size / (double)pixelWidth, down = Size / (double)pixelHeight;
        double zoom = design.Zoom / 100.0;
        double width, height;
        if (design.Fit == ImageFit.Stretch)
            (width, height) = (Size * zoom, Size * zoom);
        else
        {
            double scale = (design.Fit == ImageFit.Fill ? Math.Max(across, down) : Math.Min(across, down)) * zoom;
            (width, height) = (pixelWidth * scale, pixelHeight * scale);
        }
        return new Rect((Size - width) / 2 + design.OffsetX, (Size - height) / 2 + design.OffsetY, width, height);
    }

    /// <summary>The shape an element occupies, for selecting it in the editor.</summary>
    public static Geometry Outline(ScreenDesign design, ScreenElement element, ElementContent content)
    {
        switch (element.Kind)
        {
            case ElementKind.Gauge:
                var ring = Arc(element, element.Start, element.Start + element.Sweep)
                    .GetWidenedPathGeometry(new Pen(Brushes.Black, element.Size + 4));
                ring.FillRule = FillRule.Nonzero;
                return ring;
            case ElementKind.Bar or ElementKind.Line:
                var bar = BarArea(element);
                bar.Inflate(2, Math.Max(2, (10 - bar.Height) / 2));
                return new RectangleGeometry(bar);
            default:
                var text = Format(design, element, content.Text ?? "", Brushes.White);
                var origin = new Point(element.X - text.Width / 2, element.Y - text.Height / 2);
                // Fit the letters themselves; the line box overlaps neighbouring items.
                var area = text.BuildGeometry(origin).Bounds;
                if (area.IsEmpty)
                    area = new Rect(element.X - 6, origin.Y, 12, text.Height);
                area.Inflate(Math.Max(3, (12 - area.Width) / 2), Math.Max(3, (12 - area.Height) / 2));
                return new RectangleGeometry(area);
        }
    }

    /// <summary>The topmost element at a point on the screen, or -1.</summary>
    public static int HitTest(ScreenDesign design, IReadOnlyList<ElementContent> content, Point point)
    {
        for (int i = Math.Min(design.Elements.Count, content.Count) - 1; i >= 0; i--)
        {
            if (Outline(design, design.Elements[i], content[i]).FillContains(point))
                return i;
        }
        return -1;
    }

    private static void DrawElement(
        DrawingContext canvas, ScreenDesign design, ScreenElement element, ElementContent content)
    {
        var color = ColorOf(design, element, content.Heat);
        switch (element.Kind)
        {
            case ElementKind.Gauge:
                double end = element.Start + element.Sweep;
                canvas.DrawGeometry(null, new Pen(Brush(design.TrackColor), element.Size),
                    Arc(element, element.Start, end));
                if (content.Fill > 0)
                    canvas.DrawGeometry(null, new Pen(color, element.Size),
                        Arc(element, element.Start, element.Start + element.Sweep * content.Fill / 100.0));
                break;
            case ElementKind.Bar:
                var area = BarArea(element);
                double round = area.Height / 2;
                canvas.DrawRoundedRectangle(Brush(design.TrackColor), null, area, round, round);
                if (content.Fill > 0)
                {
                    area.Width *= content.Fill / 100.0;
                    canvas.DrawRoundedRectangle(color, null, area, round, round);
                }
                break;
            case ElementKind.Line:
                canvas.DrawRectangle(color, null, BarArea(element));
                break;
            default:
                var text = Format(design, element, content.Text ?? "", color);
                canvas.DrawText(text, new Point(element.X - text.Width / 2, element.Y - text.Height / 2));
                break;
        }
    }

    private static Brush ColorOf(ScreenDesign design, ScreenElement element, Heat heat)
    {
        if (element.Color is { } chosen)
            return Brush(chosen);
        return heat switch
        {
            Heat.Cool => Brush(design.CoolColor),
            Heat.Warm => Brush(design.WarmColor),
            Heat.Hot => Brush(design.HotColor),
            Heat.Unknown => new SolidColorBrush(Unknown),
            _ => element.Kind switch
            {
                ElementKind.Gauge or ElementKind.Bar => Brush(design.CoolColor),
                ElementKind.Line => Brush(design.TrackColor),
                _ => Brushes.White,
            },
        };
    }

    private static Rect BarArea(ScreenElement element) =>
        new(element.X - element.Length / 2.0, element.Y - element.Size / 2.0, element.Length, element.Size);

    private static Geometry Arc(ScreenElement element, double from, double to)
    {
        // A full circle would start and end at the same point and vanish.
        if (Math.Abs(to - from) >= 359.9)
            return new EllipseGeometry(new Point(element.X, element.Y), element.Length, element.Length);

        Point At(double degrees)
        {
            double radians = degrees * Math.PI / 180;
            return new Point(element.X + element.Length * Math.Cos(radians),
                element.Y + element.Length * Math.Sin(radians));
        }

        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(At(from), false, false);
            path.ArcTo(At(to), new Size(element.Length, element.Length), 0, Math.Abs(to - from) > 180,
                to > from ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
        }
        return geometry;
    }

    private static FormattedText Format(ScreenDesign design, ScreenElement element, string text, Brush brush)
    {
        var face = new Typeface(new FontFamily(design.Font), FontStyles.Normal,
            element.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        return new FormattedText(
            text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, element.Size, brush, 1.0);
    }

    private static SolidColorBrush Brush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}
