#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using GrpcDotNetNamedPipes;
using Microsoft.Extensions.Logging;
using NAPS2.Remoting.Worker;
using NAPS2.Scan;
using NAPS2.Scan.Exceptions;
using NAPS2.Scan.Internal.Twain;
using NSubstitute;
using Xunit;

namespace NAPS2.Sdk.Tests.Worker;

public class WorkerDiagnosticsTests : ContextualTests
{
    [Fact]
    public void FormatAndParseLineRoundTripsAllLevelsAndCollapsesMultilineException()
    {
        var ex = new InvalidOperationException("first line\r\nsecond line");
        var formatted = WorkerDiagnostics.FormatLine(LogLevel.Error, "driver failed", ex);

        Assert.DoesNotContain('\n', formatted);
        Assert.DoesNotContain('\r', formatted);
        var (level, message) = WorkerDiagnostics.ParseLine("stderr", formatted);

        Assert.Equal(LogLevel.Error, level);
        Assert.Contains("driver failed", message);
        Assert.Contains("first line | second line", message);
    }

    [Theory]
    [InlineData("stderr", "unformatted native crash", LogLevel.Error)]
    [InlineData("stdout", "unexpected stdout text", LogLevel.Information)]
    [InlineData("stderr", "[NAPS2.WORKER:WRN] twain warning", LogLevel.Warning)]
    [InlineData("stderr", "[NAPS2.WORKER:CRT] fatal", LogLevel.Critical)]
    [InlineData("stderr", "[NAPS2.WORKER:DBG] detail", LogLevel.Debug)]
    [InlineData("stderr", "[NAPS2.WORKER:UNKNOWN] odd tag", LogLevel.Warning)]
    public void ParseLineMapsPrefixedAndRawOutputToExpectedLevel(string source, string raw, LogLevel expected)
    {
        var (level, _) = WorkerDiagnostics.ParseLine(source, raw);
        Assert.Equal(expected, level);
    }

    [Fact]
    public void RecordOutputBoundsRecentLinesAndIgnoresWhitespace()
    {
        var logger = new RecordingLogger();
        var diagnostics = new WorkerDiagnostics(4242, logger, () => default);

        diagnostics.RecordOutput("stderr", "   ");
        diagnostics.RecordOutput("stderr", null);
        Assert.Empty(logger.Entries);

        for (int i = 1; i <= 25; i++)
        {
            diagnostics.RecordOutput("stderr", $"[NAPS2.WORKER:WRN] line {i}");
        }

        var recent = diagnostics.GetRecentOutputSnapshot();
        Assert.Equal(20, recent.Length);
        Assert.Contains("line 6", recent[0]);
        Assert.Contains("line 25", recent[^1]);
        Assert.Equal(25, logger.Entries.Count);
        Assert.All(logger.Entries, e => Assert.Equal(LogLevel.Warning, e.Level));
    }

    [Fact]
    public void LogUnavailableFormatsNegativeNtStatusExitCodeAndRecentOutput()
    {
        var logger = new RecordingLogger();
        var diagnostics = new WorkerDiagnostics(
            7777,
            logger,
            () => new WorkerProcessSnapshot(
                Pid: 7777,
                HasExited: true,
                ExitCode: unchecked((int)0xC0000005),
                WorkingSetMb: null,
                PrivateMemoryMb: null,
                PeakWorkingSetMb: 1420.5,
                PeakVirtualMb: 1998.2));
        diagnostics.RecordOutput("stderr", "[NAPS2.WORKER:ERR] PANAS5078NW transfer error");

        diagnostics.LogUnavailable("TwainScan",
            new RpcException(new Status(StatusCode.Unavailable, "failed to connect to all addresses")));

        var entry = Assert.Single(logger.Entries, e => e.Message.Contains("Worker unavailable during TwainScan"));
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("pid=7777", entry.Message);
        Assert.Contains("hasExited=True", entry.Message);
        Assert.Contains("-1073741819 (0xC0000005)", entry.Message);
        Assert.Contains("peakWorkingSetMB=1420.5", entry.Message);
        Assert.Contains("peakVirtualMB=1998.2", entry.Message);
        Assert.Contains("PANAS5078NW transfer error", entry.Message);
    }

    [Fact]
    public void LogUnavailableDistinguishesAliveWorkerAndHandlesSnapshotFailure()
    {
        var logger = new RecordingLogger();
        var aliveDiagnostics = new WorkerDiagnostics(
            8888,
            logger,
            () => new WorkerProcessSnapshot(8888, false, null, 256.4, 180.1, 300.0, 512.0));

        aliveDiagnostics.LogUnavailable("TwainScan",
            new RpcException(new Status(StatusCode.Unavailable, "pipe broken")));

        var aliveEntry = Assert.Single(logger.Entries);
        Assert.Contains("hasExited=False", aliveEntry.Message);
        Assert.Contains("exitCode=running", aliveEntry.Message);
        Assert.Contains("workingSetMB=256.4", aliveEntry.Message);

        var failingDiagnostics = new WorkerDiagnostics(
            9999,
            logger,
            () => throw new InvalidOperationException("handle closed"));
        failingDiagnostics.LogUnavailable("TwainGetCaps",
            new RpcException(new Status(StatusCode.Unavailable, "eof")));

        Assert.Equal(2, logger.Entries.Count);
        Assert.Contains("pid=9999", logger.Entries[1].Message);
    }

    [Fact]
    public void WorkerStderrLoggerFiltersBelowMinLevelAndFlushes()
    {
        using var writer = new StringWriter();
        var logger = new WorkerStderrLogger(writer, LogLevel.Information);

        logger.LogDebug("ignored debug");
        logger.LogInformation("info message");
        logger.LogError(new IOException("disk full"), "error message");

        var lines = writer.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("[NAPS2.WORKER:INF] info message", lines[0]);
        Assert.StartsWith("[NAPS2.WORKER:ERR] error message | System.IO.IOException: disk full", lines[1]);
    }

    [Fact]
    public async Task TwainScanLogsWorkerDiagnosticsWhenPipeDropsUnexpectedly()
    {
        var pipeName = $"WorkerDiagTests.{Path.GetRandomFileName()}";
        var logger = new RecordingLogger();
        var diagnostics = new WorkerDiagnostics(
            54321,
            logger,
            () => new WorkerProcessSnapshot(54321, true, unchecked((int)0xE0434352), null, null, 1500.0, 2040.0));
        diagnostics.RecordOutput("stderr", "[NAPS2.WORKER:ERR] simulated fatal crash");

        var serverTask = Task.Run(async () =>
        {
            using var pipe = new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Message,
                PipeOptions.Asynchronous);
            await pipe.WaitForConnectionAsync();
            var buf = new byte[4096];
            _ = await pipe.ReadAsync(buf.AsMemory(0, buf.Length));
            // Drop the pipe abruptly without sending gRPC trailers, matching a worker crash.
        });

        var adapter = new WorkerServiceAdapter(new NamedPipeChannel(".", pipeName), diagnostics);
        var twainEvents = Substitute.For<ITwainEvents>();

        var ex = await Assert.ThrowsAsync<ScanDriverUnknownException>(
            () => adapter.TwainScan(new ScanOptions(), CancellationToken.None, twainEvents));
        await serverTask;

        Assert.Equal(PlatformCompat.System.WorkerCrashMessage, ex.Message);
        var entry = Assert.Single(logger.Entries, e => e.Message.Contains("Worker unavailable during TwainScan"));
        Assert.Contains("pid=54321", entry.Message);
        Assert.Contains("0xE0434352", entry.Message);
        Assert.Contains("peakVirtualMB=2040.0", entry.Message);
        Assert.Contains("simulated fatal crash", entry.Message);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (Entries)
            {
                Entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }
}
