using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.Extensions.Logging;

namespace NAPS2.Remoting.Worker;

internal readonly record struct WorkerProcessSnapshot(
    int Pid,
    bool HasExited,
    int? ExitCode,
    double? WorkingSetMb,
    double? PrivateMemoryMb,
    double? PeakWorkingSetMb,
    double? PeakVirtualMb);

internal sealed class WorkerDiagnostics
{
    private const string PrefixStart = "[NAPS2.WORKER:";
    private const int MaxRecentLines = 20;
    private const int MaxLineLength = 2000;
    private const int ExitGracePeriodMs = 200;

    private readonly Process? _process;
    private readonly int _pid;
    private readonly ILogger _logger;
    private readonly Func<WorkerProcessSnapshot> _snapshotProvider;
    private readonly Queue<string> _recentOutput = new();
    private readonly object _lock = new();

    public WorkerDiagnostics(Process process, ILogger logger)
        : this(process.Id, logger, () => CaptureSnapshot(process))
    {
        _process = process;
    }

    internal WorkerDiagnostics(int pid, ILogger logger, Func<WorkerProcessSnapshot> snapshotProvider)
    {
        _pid = pid;
        _logger = logger;
        _snapshotProvider = snapshotProvider;
    }

    public void StartDraining()
    {
        if (_process == null)
        {
            return;
        }
        DrainStream(_process.StandardOutput, "stdout");
        DrainStream(_process.StandardError, "stderr");
    }

    public void RecordOutput(string source, string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }
        var trimmed = Truncate(line!.TrimEnd('\r', '\n'));
        var (level, message) = ParseLine(source, trimmed);
        lock (_lock)
        {
            if (_recentOutput.Count >= MaxRecentLines)
            {
                _recentOutput.Dequeue();
            }
            _recentOutput.Enqueue($"{source}: {trimmed}");
        }
        _logger.Log(level, "Worker {WorkerPid} {Source}: {Message}", _pid, source, message);
    }

    public void LogUnavailable(string operation, RpcException exception)
    {
        var snapshot = SafeCaptureSnapshot();
        var exitCodeText = snapshot.HasExited && snapshot.ExitCode.HasValue
            ? $"{snapshot.ExitCode.Value} (0x{unchecked((uint)snapshot.ExitCode.Value):X8})"
            : snapshot.HasExited
                ? "unknown"
                : "running";
        var recent = GetRecentOutputSnapshot();
        _logger.LogError(
            "Worker unavailable during {Operation}: pid={WorkerPid}, hasExited={HasExited}, exitCode={ExitCode}, " +
            "workingSetMB={WorkingSetMb}, privateMB={PrivateMemoryMb}, peakWorkingSetMB={PeakWorkingSetMb}, " +
            "peakVirtualMB={PeakVirtualMb}, rpcDetail={RpcDetail}, recentOutput={RecentOutput}",
            operation,
            snapshot.Pid,
            snapshot.HasExited,
            exitCodeText,
            FormatMb(snapshot.WorkingSetMb),
            FormatMb(snapshot.PrivateMemoryMb),
            FormatMb(snapshot.PeakWorkingSetMb),
            FormatMb(snapshot.PeakVirtualMb),
            exception.Status.Detail,
            recent.Length == 0 ? "(none)" : string.Join(" || ", recent));
    }

    public string[] GetRecentOutputSnapshot()
    {
        lock (_lock)
        {
            return _recentOutput.ToArray();
        }
    }

    internal static string FormatLine(LogLevel level, string message, Exception? exception)
    {
        var tag = level switch
        {
            LogLevel.Critical => "CRT",
            LogLevel.Error => "ERR",
            LogLevel.Warning => "WRN",
            LogLevel.Information => "INF",
            LogLevel.Debug => "DBG",
            LogLevel.Trace => "TRC",
            _ => "INF"
        };
        var body = exception == null ? message : $"{message} | {exception}";
        return $"{PrefixStart}{tag}] {CollapseNewlines(body)}";
    }

    internal static (LogLevel Level, string Message) ParseLine(string source, string line)
    {
        if (line.StartsWith(PrefixStart, StringComparison.Ordinal))
        {
            var closeIndex = line.IndexOf(']', PrefixStart.Length);
            if (closeIndex > PrefixStart.Length)
            {
                var tag = line.Substring(PrefixStart.Length, closeIndex - PrefixStart.Length);
                var level = tag switch
                {
                    "CRT" => LogLevel.Critical,
                    "ERR" => LogLevel.Error,
                    "WRN" => LogLevel.Warning,
                    "INF" => LogLevel.Information,
                    "DBG" => LogLevel.Debug,
                    "TRC" => LogLevel.Trace,
                    _ => LogLevel.Warning
                };
                var rest = closeIndex + 1 < line.Length ? line.Substring(closeIndex + 1).TrimStart() : "";
                return (level, rest);
            }
        }
        return (string.Equals(source, "stderr", StringComparison.OrdinalIgnoreCase)
            ? LogLevel.Error
            : LogLevel.Information, line);
    }

    private void DrainStream(StreamReader reader, string source)
    {
        Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line == null)
                    {
                        break;
                    }
                    RecordOutput(source, line);
                }
            }
            catch (ObjectDisposedException)
            {
            }
            catch (IOException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        }).AssertNoAwait();
    }

    private WorkerProcessSnapshot SafeCaptureSnapshot()
    {
        try
        {
            return _snapshotProvider();
        }
        catch
        {
            return new WorkerProcessSnapshot(_pid, false, null, null, null, null, null);
        }
    }

    private static WorkerProcessSnapshot CaptureSnapshot(Process process)
    {
        var pid = TryRead(() => process.Id) ?? -1;
        var hasExited = TryRead(() => process.HasExited) ?? false;
        if (!hasExited)
        {
            TryAction(() => process.WaitForExit(ExitGracePeriodMs));
            TryAction(process.Refresh);
            hasExited = TryRead(() => process.HasExited) ?? false;
        }
        else
        {
            TryAction(process.Refresh);
        }

        int? exitCode = hasExited ? TryRead(() => process.ExitCode) : null;
        double? workingSetMb = hasExited ? null : BytesToMb(TryRead(() => process.WorkingSet64));
        double? privateMb = hasExited ? null : BytesToMb(TryRead(() => process.PrivateMemorySize64));
        double? peakWorkingSetMb = BytesToMb(TryRead(() => process.PeakWorkingSet64));
        double? peakVirtualMb = BytesToMb(TryRead(() => process.PeakVirtualMemorySize64));

        return new WorkerProcessSnapshot(pid, hasExited, exitCode, workingSetMb, privateMb, peakWorkingSetMb,
            peakVirtualMb);
    }

    private static double? BytesToMb(long? bytes) =>
        bytes.HasValue && bytes.Value > 0 ? Math.Round(bytes.Value / (1024.0 * 1024.0), 1) : null;

    private static string FormatMb(double? mb) =>
        mb.HasValue ? mb.Value.ToString("0.0", CultureInfo.InvariantCulture) : "n/a";

    private static string CollapseNewlines(string value) =>
        value.Replace("\r\n", " | ").Replace("\n", " | ").Replace("\r", " | ");

    private static string Truncate(string value) =>
        value.Length <= MaxLineLength ? value : value.Substring(0, MaxLineLength) + "...";

    private static T? TryRead<T>(Func<T> getter) where T : struct
    {
        try
        {
            return getter();
        }
        catch
        {
            return null;
        }
    }

    private static void TryAction(Action action)
    {
        try
        {
            action();
        }
        catch
        {
        }
    }
}
