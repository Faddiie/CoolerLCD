using System.Text;

namespace CoolerLcd.Core;

/// <summary>
/// Packet format of the 240x240 LCD that enumerates as USB HID 2000:3000.
/// </summary>
/// <remarks>
/// An image is a 32-byte header followed by a baseline JPEG. Commands are
/// "CRT" 00 00, a three letter name, 00 00 and one argument byte. Either is cut
/// into 1024-byte pieces, the last padded with zeros, and each piece is written
/// as one HID output report with report ID 0.
///
/// The image header and brightness command follow the public domain project
/// github.com/CabraLoca69/control-fx360lcd. All commands were checked against
/// the bytes built by the manufacturer's own Windows software.
/// </remarks>
public static class LcdProtocol
{
    public const ushort VendorId = 0x2000;
    public const ushort ProductId = 0x3000;
    public const int ScreenSize = 240;

    public const int PayloadSize = 1024;
    public const int ReportSize = PayloadSize + 1; // report ID byte + payload
    public const int HeaderSize = 32;
    public const int MaxJpegSize = 0xFFFF - HeaderSize;

    public static byte[] Image(ReadOnlySpan<byte> jpeg)
    {
        if (jpeg.Length < 2 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
            throw new ArgumentException("Data is not a JPEG.", nameof(jpeg));
        if (jpeg.Length > MaxJpegSize)
            throw new ArgumentException($"JPEG is {jpeg.Length} bytes; the limit is {MaxJpegSize}.", nameof(jpeg));

        var stream = new byte[HeaderSize + jpeg.Length];
        "CRT"u8.CopyTo(stream);
        "DRA"u8.CopyTo(stream.AsSpan(5));
        stream[10] = (byte)(stream.Length >> 8);
        stream[11] = (byte)stream.Length;
        stream[12] = 0xB1;
        jpeg.CopyTo(stream.AsSpan(HeaderSize));
        return stream;
    }

    /// <summary>Turns the screen on. Needed after the manufacturer's app has quit.</summary>
    public static byte[] Wake() => Command("DIS", 1);

    public static byte[] ScreenOff() => Command("HAN", 1);

    public static byte[] Brightness(int percent)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(percent, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percent, 100);
        return Command("LIG", (byte)percent);
    }

    /// <summary>Splits a stream into complete HID output reports.</summary>
    public static List<byte[]> Reports(ReadOnlySpan<byte> stream)
    {
        var reports = new List<byte[]>((stream.Length + PayloadSize - 1) / PayloadSize);
        for (int start = 0; start < stream.Length; start += PayloadSize)
        {
            var report = new byte[ReportSize]; // report[0] stays 0: the report ID
            stream.Slice(start, Math.Min(PayloadSize, stream.Length - start)).CopyTo(report.AsSpan(1));
            reports.Add(report);
        }
        return reports;
    }

    private static byte[] Command(string name, byte argument)
    {
        var packet = new byte[11];
        "CRT"u8.CopyTo(packet);
        Encoding.ASCII.GetBytes(name, packet.AsSpan(5, 3));
        packet[10] = argument;
        return packet;
    }
}
