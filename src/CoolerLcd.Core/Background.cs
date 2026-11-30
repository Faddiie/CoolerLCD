using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CoolerLcd.Core;

/// <summary>A background picture: one frame, or several for an animated GIF.</summary>
public sealed class Background
{
    private const long MaxFileBytes = 64 * 1024 * 1024;
    private const int MaxSide = 4096;
    private const int MaxFrames = 600;

    /// <summary>Short side kept in memory: twice the screen, to allow zooming.</summary>
    private const int KeptSide = LcdProtocol.ScreenSize * 2;

    private const long PixelBudget = 24_000_000; // about 96 MB across all frames

    private readonly int[] _ends; // running total of frame times, in milliseconds

    private Background(IReadOnlyList<BitmapSource> frames, IReadOnlyList<int> delays)
    {
        Frames = frames;
        _ends = new int[delays.Count];
        int total = 0;
        for (int i = 0; i < delays.Count; i++)
            _ends[i] = total += delays[i];
    }

    /// <summary>Frozen pictures, safe to use from any thread.</summary>
    public IReadOnlyList<BitmapSource> Frames { get; }

    public bool IsAnimated => Frames.Count > 1;

    /// <summary>The frame showing this long after the start, and when the next one begins.</summary>
    public (int Index, long MillisecondsLeft) FrameAt(long milliseconds)
    {
        if (!IsAnimated)
            return (0, long.MaxValue);
        int position = (int)(milliseconds % _ends[^1]);
        int found = Array.BinarySearch(_ends, position);
        int index = found >= 0 ? found + 1 : ~found;
        return (index, _ends[index] - position);
    }

    /// <summary>Loads a picture. Throws IOException with a message for the user on failure.</summary>
    public static Background Load(string path)
    {
        try
        {
            if (new FileInfo(path).Length > MaxFileBytes)
                throw new IOException("The background picture is larger than 64 MB.");
            using var file = File.OpenRead(path);
            // Delayed creation: the size is checked before pixels are decoded.
            var decoder = BitmapDecoder.Create(
                file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
            var first = decoder.Frames[0];
            if (first.PixelWidth > MaxSide || first.PixelHeight > MaxSide)
                throw new IOException($"The background picture is wider or taller than {MaxSide} pixels.");
            return decoder is GifBitmapDecoder && decoder.Frames.Count > 1
                ? Animation(decoder)
                : new Background([Shrunk(first, KeptSide / (double)Math.Min(first.PixelWidth, first.PixelHeight))], [0]);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or NotSupportedException
            or FileFormatException or ArgumentException or OverflowException or InvalidOperationException
            or System.Runtime.InteropServices.COMException)
        {
            throw new IOException("The background picture could not be opened.", error);
        }
    }

    /// <summary>
    /// Builds complete pictures from a GIF, whose frames often hold only the
    /// part that changed.
    /// </summary>
    private static Background Animation(BitmapDecoder decoder)
    {
        int width = Number(decoder.Metadata, "/logscrdesc/Width", decoder.Frames[0].PixelWidth);
        int height = Number(decoder.Metadata, "/logscrdesc/Height", decoder.Frames[0].PixelHeight);
        if (width is <= 0 or > MaxSide || height is <= 0 or > MaxSide)
            throw new IOException($"The animation is wider or taller than {MaxSide} pixels.");

        int count = Math.Min(decoder.Frames.Count, MaxFrames);
        double scale = Math.Min(KeptSide / (double)Math.Min(width, height),
            Math.Sqrt(PixelBudget / ((double)width * height * count)));
        var canvas = new int[width * height];
        var frames = new List<BitmapSource>(count);
        var delays = new List<int>(count);

        for (int i = 0; i < count; i++)
        {
            var frame = decoder.Frames[i];
            var metadata = frame.Metadata as BitmapMetadata;
            int left = Number(metadata, "/imgdesc/Left", 0);
            int top = Number(metadata, "/imgdesc/Top", 0);
            int disposal = Number(metadata, "/grctlext/Disposal", 0);
            int delay = Number(metadata, "/grctlext/Delay", 0) * 10;

            var pixels = new int[frame.PixelWidth * frame.PixelHeight];
            new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0)
                .CopyPixels(pixels, frame.PixelWidth * 4, 0);
            var before = disposal == 3 ? (int[])canvas.Clone() : null;
            var area = Rectangle.Within(left, top, frame.PixelWidth, frame.PixelHeight, width, height);

            for (int y = area.Top; y < area.Bottom; y++)
                for (int x = area.Left; x < area.Right; x++)
                {
                    int pixel = pixels[(y - top) * frame.PixelWidth + (x - left)];
                    if ((pixel >>> 24) != 0) // transparent pixels leave what was there
                        canvas[y * width + x] = pixel;
                }

            var whole = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, canvas, width * 4);
            frames.Add(Shrunk(whole, scale));
            // Very short times are treated as 100 ms, as web browsers do.
            delays.Add(delay < 20 ? 100 : delay);

            if (disposal == 2)
                for (int y = area.Top; y < area.Bottom; y++)
                    Array.Clear(canvas, y * width + area.Left, area.Right - area.Left);
            else if (before is not null)
                canvas = before;
        }
        return new Background(frames, delays);
    }

    private static BitmapSource Shrunk(BitmapSource source, double scale)
    {
        BitmapSource result = scale < 1 ? new TransformedBitmap(source, new ScaleTransform(scale, scale)) : source;
        var copy = new WriteableBitmap(result);
        copy.Freeze();
        return copy;
    }

    private static int Number(ImageMetadata? metadata, string query, int fallback) =>
        metadata is BitmapMetadata data && data.ContainsQuery(query)
            ? Convert.ToInt32(data.GetQuery(query))
            : fallback;

    private readonly record struct Rectangle(int Left, int Top, int Right, int Bottom)
    {
        public static Rectangle Within(int left, int top, int width, int height, int maxWidth, int maxHeight)
        {
            int x = Math.Clamp(left, 0, maxWidth), y = Math.Clamp(top, 0, maxHeight);
            return new(x, y, Math.Clamp(left + width, x, maxWidth), Math.Clamp(top + height, y, maxHeight));
        }
    }
}
