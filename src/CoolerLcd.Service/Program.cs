// The sensor service: reads the CPU temperature with administrator rights and
// publishes it, and does nothing else.
//
//   CoolerLCD.Service.exe install     register and start the service (administrator)
//   CoolerLCD.Service.exe uninstall   stop and remove it (administrator)
//   CoolerLCD.Service.exe run         used by Windows to run the service
//   CoolerLCD.Service.exe console     run in this window, for troubleshooting
using CoolerLcd.Core;
using CoolerLcd.Service;

return args switch
{
    ["run"] => WindowsService.Run(ServiceSetup.Name, Publish),
    ["console"] => RunInConsole(),
    ["install"] => ServiceSetup.Install(Environment.ProcessPath!),
    ["uninstall"] => ServiceSetup.Uninstall(),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("Use one of: install, uninstall, run, console.");
    return 2;
}

static void Publish(CancellationToken stop)
{
    HardwareSensors? sensors = null;
    try
    {
        var server = new SensorPipeServer(
            () => (sensors ??= new HardwareSensors(graphics: false)).Read(null).Cpu?.Temperature,
            SensorPipe.Name,
            TimeSpan.FromSeconds(1));
        server.RunAsync(stop).GetAwaiter().GetResult();
    }
    finally
    {
        sensors?.Dispose();
    }
}

static int RunInConsole()
{
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        stop.Cancel();
    };
    Console.WriteLine("Publishing the CPU temperature. Ctrl+C stops.");
    Publish(stop.Token);
    return 0;
}
