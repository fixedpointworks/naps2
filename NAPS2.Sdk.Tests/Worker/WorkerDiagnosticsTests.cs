#nullable enable
using System.IO.Pipes;
using System.Threading;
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
    private static readonly TimeSpan LogWaitTimeout = TimeSpan.FromSeconds(5);

    [PlatformFact(include: PlatformFlags.Windows)]
    public async Task ParentForwardsStderrAndStdoutAndLogsNonZeroExit()
    {
        var scriptPath = WriteBatchScript("worker_crash.cmd",
            "@echo off",
            "echo ready",
            "(",
            "echo first stderr line",
            "echo.",
            "echo burst 1",
            "echo burst 2",
            "echo burst 3",
            ")>&2",
            "echo post-ready stdout",
            "exit /b -1073741819");

        var logger = new RecordingLogger();
        var factory = new WorkerFactory(scriptPath);
        using var proc = factory.StartWorkerProcess(WorkerType.Native, logger);
        var pid = proc.Id;

        await proc.WaitForExitAsync();
        await logger.WaitForAsync(entries =>
            entries.Any(e => e.Message.StartsWith($"Worker {pid} exited with code ", StringComparison.Ordinal)) &&
            entries.Any(e => e.Message == $"Worker {pid}: burst 3") &&
            entries.Any(e => e.Message == $"Worker {pid}: post-ready stdout"),
            LogWaitTimeout);

        var entries = logger.Snapshot();
        var expectedStderrLines = new[]
        {
            $"Worker {pid}: first stderr line",
            $"Worker {pid}: ",
            $"Worker {pid}: burst 1",
            $"Worker {pid}: burst 2",
            $"Worker {pid}: burst 3"
        };
        var stderrEntries = entries
            .Where(e => expectedStderrLines.Contains(e.Message))
            .ToList();
        Assert.Equal(expectedStderrLines, stderrEntries.Select(e => e.Message));
        Assert.All(stderrEntries, e => Assert.Equal(LogLevel.Information, e.Level));

        var stdoutEntry = Assert.Single(entries, e => e.Message == $"Worker {pid}: post-ready stdout");
        Assert.Equal(LogLevel.Information, stdoutEntry.Level);
        Assert.DoesNotContain(entries, e => e.Message == $"Worker {pid}: ready");

        var exitEntry = Assert.Single(entries,
            e => e.Message.StartsWith($"Worker {pid} exited with code ", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Error, exitEntry.Level);
        Assert.Equal($"Worker {pid} exited with code -1073741819 (0xC0000005)", exitEntry.Message);
    }

    [PlatformFact(include: PlatformFlags.Windows)]
    public async Task ParentLogsZeroExitAtInformation()
    {
        var scriptPath = WriteBatchScript("worker_ok.cmd",
            "@echo off",
            "echo ready",
            "(echo clean shutdown)>&2",
            "exit /b 0");

        var logger = new RecordingLogger();
        var factory = new WorkerFactory(scriptPath);
        using var proc = factory.StartWorkerProcess(WorkerType.Native, logger);
        var pid = proc.Id;

        await proc.WaitForExitAsync();
        await logger.WaitForAsync(entries =>
            entries.Any(e => e.Message == $"Worker {pid}: clean shutdown") &&
            entries.Any(e => e.Message.StartsWith($"Worker {pid} exited with code ", StringComparison.Ordinal)),
            LogWaitTimeout);

        var entries = logger.Snapshot();
        var stderrEntry = Assert.Single(entries, e => e.Message == $"Worker {pid}: clean shutdown");
        Assert.Equal(LogLevel.Information, stderrEntry.Level);

        var exitEntry = Assert.Single(entries,
            e => e.Message.StartsWith($"Worker {pid} exited with code ", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, exitEntry.Level);
        Assert.Equal($"Worker {pid} exited with code 0 (0x00000000)", exitEntry.Message);
    }

    [PlatformFact(include: PlatformFlags.Windows)]
    public async Task StartFailsWithoutHangingWhenWorkerExitsBeforeReadyAndForwardsStderr()
    {
        var scriptPath = WriteBatchScript("worker_no_ready.cmd",
            "@echo off",
            "(",
            "echo startup failure line 1",
            "echo startup failure line 2",
            ")>&2",
            "exit /b 5");

        var logger = new RecordingLogger();
        var factory = new WorkerFactory(scriptPath);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            factory.StartWorkerProcess(WorkerType.Native, logger));
        Assert.Equal("Unknown problem starting the worker.", ex.Message);

        await logger.WaitForAsync(entries =>
            entries.Any(e => e.Message.EndsWith(": startup failure line 2", StringComparison.Ordinal)) &&
            entries.Any(e => e.Message.Contains("exited with code 5 (0x00000005)", StringComparison.Ordinal)),
            LogWaitTimeout);

        var entries = logger.Snapshot();
        var exitEntry = Assert.Single(entries,
            e => e.Message.Contains("exited with code 5 (0x00000005)", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Error, exitEntry.Level);
        var pidToken = exitEntry.Message.Split(' ')[1];
        Assert.Contains(entries, e => e.Level == LogLevel.Information && e.Message == $"Worker {pidToken}: startup failure line 1");
        Assert.Contains(entries, e => e.Level == LogLevel.Information && e.Message == $"Worker {pidToken}: startup failure line 2");
    }

    [PlatformFact(include: PlatformFlags.Windows)]
    public async Task TwainScanThrowsWorkerCrashWithRpcExceptionWhenPipeDropsUnexpectedly()
    {
        var pipeName = $"WorkerDiagTests.{Path.GetRandomFileName()}";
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

        var adapter = new WorkerServiceAdapter(new NamedPipeChannel(".", pipeName));
        var twainEvents = Substitute.For<ITwainEvents>();

        var ex = await Assert.ThrowsAsync<ScanDriverUnknownException>(
            () => adapter.TwainScan(new ScanOptions(), CancellationToken.None, twainEvents));
        await serverTask;

        Assert.Equal(PlatformCompat.System.WorkerCrashMessage, ex.Message);
        var rpcEx = Assert.IsType<RpcException>(ex.InnerException);
        Assert.Equal(StatusCode.Unavailable, rpcEx.StatusCode);
    }

    [Fact]
    public void WorkerStderrLoggerWritesDebugAndAboveAndIncludesException()
    {
        using var writer = new StringWriter();
        var logger = new WorkerStderrLogger(writer);

        Assert.False(logger.IsEnabled(LogLevel.Trace));
        Assert.False(logger.IsEnabled(LogLevel.None));
        Assert.True(logger.IsEnabled(LogLevel.Debug));

        logger.LogTrace("ignored trace");
        logger.Log(LogLevel.None, "ignored none");
        logger.LogDebug("NAPS2.TW - Opening session");
        logger.LogInformation("info message");
        logger.LogWarning("warn message");
        logger.LogError(new InvalidOperationException("first line\nsecond line"), "error message");
        logger.LogCritical("critical message");

        var output = writer.ToString();
        Assert.DoesNotContain("ignored trace", output);
        Assert.DoesNotContain("ignored none", output);

        var lines = output.Split(["\r\n", "\n"], StringSplitOptions.None);
        Assert.Contains("Debug: NAPS2.TW - Opening session", lines);
        Assert.Contains("Information: info message", lines);
        Assert.Contains("Warning: warn message", lines);
        Assert.Contains("Error: error message", lines);
        Assert.Contains("System.InvalidOperationException: first line", lines);
        Assert.Contains("second line", lines);
        Assert.Contains("Critical: critical message", lines);
    }

    private string WriteBatchScript(string fileName, params string[] lines)
    {
        var path = P(fileName);
        File.WriteAllText(path, string.Join("\r\n", lines) + "\r\n");
        return path;
    }

    private sealed class RecordingLogger : ILogger
    {
        private readonly List<(LogLevel Level, string Message)> _entries = [];
        private readonly SemaphoreSlim _signal = new(0);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (_entries)
            {
                _entries.Add((logLevel, formatter(state, exception)));
            }
            _signal.Release();
        }

        public List<(LogLevel Level, string Message)> Snapshot()
        {
            lock (_entries)
            {
                return [.. _entries];
            }
        }

        public async Task WaitForAsync(Func<IReadOnlyList<(LogLevel Level, string Message)>, bool> condition,
            TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            while (true)
            {
                if (condition(Snapshot()))
                {
                    return;
                }
                await _signal.WaitAsync(cts.Token);
            }
        }
    }
}
