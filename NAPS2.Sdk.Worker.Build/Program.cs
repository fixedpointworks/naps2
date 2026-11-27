using Microsoft.Extensions.Logging;
using NAPS2.Images.Gdi;
using NAPS2.Remoting.Worker;
using NAPS2.Scan;

namespace NAPS2.Sdk.Worker;

[System.Runtime.Versioning.SupportedOSPlatform("windows7.0")]
public class Program
{
    [STAThread]
    public static void Main()
    {
        var minLevel = string.Equals(
            Environment.GetEnvironmentVariable("NAPS2_WORKER_DEBUG"),
            "1",
            StringComparison.Ordinal)
            ? LogLevel.Debug
            : LogLevel.Information;
        var logger = new WorkerStderrLogger(Console.Error, minLevel);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            logger.LogCritical(
                args.ExceptionObject as Exception,
                "Unhandled worker exception (terminating={Terminating}): {ExceptionObject}",
                args.IsTerminating,
                args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) =>
            logger.LogError(args.Exception, "Unobserved worker task exception");

        var scanningContext = new ScanningContext(new GdiImageContext())
        {
            Logger = logger
        };
        // We can't use "async Main" with STAThread
        WorkerServer.Run(scanningContext).GetAwaiter().GetResult();
    }
}