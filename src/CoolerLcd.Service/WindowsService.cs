using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CoolerLcd.Service;

/// <summary>The small part of the Windows service protocol this program needs.</summary>
internal static class WindowsService
{
    private const int OwnProcess = 0x10;
    private const int Stopped = 1, StartPending = 2, StopPending = 3, Running = 4;
    private const int AcceptStop = 0x1, AcceptShutdown = 0x4;
    private const int ControlStop = 1, ControlInterrogate = 4, ControlShutdown = 5;
    private const int NotImplemented = 120, ServiceSpecificError = 1066;

    // Windows calls these later, so they must not be garbage collected.
    private static MainFunction? _main;
    private static HandlerFunction? _handler;

    private static readonly CancellationTokenSource Stop = new();
    private static IntPtr _status;

    public static int Run(string name, Action<CancellationToken> work)
    {
        _handler = (control, _, _, _) =>
        {
            switch (control)
            {
                case ControlStop or ControlShutdown:
                    Report(StopPending);
                    Stop.Cancel();
                    return 0;
                case ControlInterrogate:
                    return 0;
                default:
                    return NotImplemented;
            }
        };
        _main = (_, _) =>
        {
            _status = RegisterServiceCtrlHandlerExW(name, _handler, IntPtr.Zero);
            if (_status == IntPtr.Zero)
                return;
            Report(StartPending);
            Report(Running);
            try
            {
                work(Stop.Token);
                Report(Stopped);
            }
            catch (Exception error)
            {
                Trace.TraceError(error.ToString());
                // A failure code makes Windows apply the restart rules.
                Report(Stopped, failed: true);
            }
        };

        var text = Marshal.StringToHGlobalUni(name);
        try
        {
            TableEntry[] table =
            [
                new() { Name = text, Main = Marshal.GetFunctionPointerForDelegate(_main) },
                default,
            ];
            if (StartServiceCtrlDispatcherW(table))
                return 0;
            var error = new Win32Exception();
            Console.Error.WriteLine($"'run' is for Windows to use. Try 'console'. ({error.Message})");
            return 1;
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }
    }

    private static void Report(int state, bool failed = false)
    {
        var status = new ServiceStatus
        {
            Type = OwnProcess,
            State = state,
            Accepts = state == Running ? AcceptStop | AcceptShutdown : 0,
            ExitCode = failed ? ServiceSpecificError : 0,
            SpecificExitCode = failed ? 1 : 0,
            WaitHint = state is StartPending or StopPending ? 10000 : 0,
        };
        SetServiceStatus(_status, ref status);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TableEntry
    {
        public IntPtr Name;
        public IntPtr Main;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public int Type;
        public int State;
        public int Accepts;
        public int ExitCode;
        public int SpecificExitCode;
        public int CheckPoint;
        public int WaitHint;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void MainFunction(int argumentCount, IntPtr arguments);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int HandlerFunction(int control, int eventType, IntPtr data, IntPtr context);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool StartServiceCtrlDispatcherW([In] TableEntry[] table);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr RegisterServiceCtrlHandlerExW(string name, HandlerFunction handler, IntPtr context);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetServiceStatus(IntPtr handle, ref ServiceStatus status);
}
