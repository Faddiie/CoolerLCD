using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Load Windows libraries only from System32, never from the program's folder.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace CoolerLcd.Core;

public sealed record HidInfo(string Path, ushort VendorId, ushort ProductId, int OutputReportLength);

/// <summary>Finds HID devices. Needs no administrator rights.</summary>
public static class HidEnumerator
{
    private const int PresentInterfaces = 0x02 | 0x10;
    private const int HidpStatusSuccess = 0x00110000;
    private const int CapsSize = 64;
    private const int OutputLengthOffset = 6;

    public static IReadOnlyList<HidInfo> Find(ushort vendorId, ushort productId)
    {
        var found = new List<HidInfo>();
        foreach (var path in InterfacePaths())
        {
            if (Describe(path) is { } info && info.VendorId == vendorId && info.ProductId == productId)
                found.Add(info);
        }
        return found;
    }

    private static List<string> InterfacePaths()
    {
        Native.HidD_GetHidGuid(out var guid);
        var set = Native.SetupDiGetClassDevsW(ref guid, null, IntPtr.Zero, PresentInterfaces);
        if (set == new IntPtr(-1))
            throw new Win32Exception();
        var paths = new List<string>();
        try
        {
            for (int index = 0; ; index++)
            {
                var data = new Native.InterfaceData { Size = Marshal.SizeOf<Native.InterfaceData>() };
                if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, index, ref data))
                    break;
                Native.SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out int needed, IntPtr.Zero);
                if (needed <= 4)
                    continue;
                var buffer = Marshal.AllocHGlobal(needed);
                try
                {
                    // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W.
                    Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                    if (Native.SetupDiGetDeviceInterfaceDetailW(set, ref data, buffer, needed, out _, IntPtr.Zero)
                        && Marshal.PtrToStringUni(buffer + 4) is { } path)
                        paths.Add(path);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }
        finally
        {
            Native.SetupDiDestroyDeviceInfoList(set);
        }
        return paths;
    }

    private static HidInfo? Describe(string path)
    {
        // Access 0 allows querying a device that another program has open.
        using var handle = Native.CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;
        var attributes = new Native.Attributes { Size = Marshal.SizeOf<Native.Attributes>() };
        if (!Native.HidD_GetAttributes(handle, ref attributes))
            return null;
        if (!Native.HidD_GetPreparsedData(handle, out var preparsed))
            return null;
        try
        {
            var caps = new byte[CapsSize];
            if (Native.HidP_GetCaps(preparsed, caps) != HidpStatusSuccess)
                return null;
            return new HidInfo(path, attributes.VendorId, attributes.ProductId,
                BitConverter.ToUInt16(caps, OutputLengthOffset));
        }
        finally
        {
            Native.HidD_FreePreparsedData(preparsed);
        }
    }
}

/// <summary>Writes output reports, giving up if the device stops accepting them.</summary>
public sealed class HidWriter : IDisposable
{
    private const uint GenericWrite = 0x40000000;
    private const uint Overlapped = 0x40000000;
    private const int IoPending = 997;

    private readonly SafeFileHandle _device;
    private readonly ManualResetEvent _done = new(false);
    private readonly IntPtr _buffer;
    private readonly IntPtr _overlapped;
    private readonly int _length;
    private readonly int _timeoutMs;
    private bool _disposed;

    public HidWriter(HidInfo info, int timeoutMs = 1000)
    {
        _length = info.OutputReportLength;
        _timeoutMs = timeoutMs;
        _device = Native.CreateFileW(info.Path, GenericWrite, 3, IntPtr.Zero, 3, Overlapped, IntPtr.Zero);
        if (_device.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            _done.Dispose();
            throw new Win32Exception(error);
        }
        // Unmanaged memory, because Windows keeps using it until the write ends.
        _buffer = Marshal.AllocHGlobal(_length);
        _overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
    }

    public void Write(byte[] report)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (report.Length != _length)
            throw new ArgumentException($"Report is {report.Length} bytes; the device expects {_length}.");

        Marshal.Copy(report, 0, _buffer, report.Length);
        var state = new NativeOverlapped { EventHandle = _done.SafeWaitHandle.DangerousGetHandle() };
        Marshal.StructureToPtr(state, _overlapped, false);

        if (!Native.WriteFile(_device, _buffer, report.Length, IntPtr.Zero, _overlapped))
        {
            int error = Marshal.GetLastPInvokeError();
            if (error != IoPending)
                throw new IOException($"Writing to the screen failed: {new Win32Exception(error).Message}");
        }
        if (!_done.WaitOne(_timeoutMs))
        {
            Native.CancelIoEx(_device, _overlapped);
            // Wait for the cancellation so the buffers are no longer in use.
            Native.GetOverlappedResult(_device, _overlapped, out _, true);
            throw new IOException("The screen did not accept data in time.");
        }
        if (!Native.GetOverlappedResult(_device, _overlapped, out int written, false))
            throw new IOException($"Writing to the screen failed: {new Win32Exception().Message}");
        if (written != report.Length)
            throw new IOException($"Short write: {written} of {report.Length} bytes.");
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _device.Dispose();
        _done.Dispose();
        Marshal.FreeHGlobal(_buffer);
        Marshal.FreeHGlobal(_overlapped);
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct InterfaceData
    {
        public int Size;
        public Guid Class;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Attributes
    {
        public int Size;
        public ushort VendorId;
        public ushort ProductId;
        public ushort Version;
    }

    [DllImport("hid.dll")]
    internal static extern void HidD_GetHidGuid(out Guid guid);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool HidD_GetAttributes(SafeFileHandle device, ref Attributes attributes);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static extern bool HidD_FreePreparsedData(IntPtr data);

    [DllImport("hid.dll")]
    internal static extern int HidP_GetCaps(IntPtr data, byte[] caps);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, string? enumerator, IntPtr parent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    internal static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr set, IntPtr device, ref Guid guid, int index, ref InterfaceData data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int needed, IntPtr device);

    [DllImport("setupapi.dll")]
    internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeFileHandle CreateFileW(
        string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool WriteFile(
        SafeFileHandle file, IntPtr buffer, int length, IntPtr written, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GetOverlappedResult(
        SafeFileHandle file, IntPtr overlapped, out int transferred, bool wait);
}
