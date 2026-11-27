using System;
using System.IO;
using Microsoft.Extensions.Logging;

namespace NAPS2.Remoting.Worker;

internal sealed class WorkerStderrLogger : ILogger
{
    private readonly TextWriter _writer;
    private readonly LogLevel _minLevel;
    private readonly object _lock = new();

    public WorkerStderrLogger(TextWriter writer, LogLevel minLevel = LogLevel.Information)
    {
        _writer = writer;
        _minLevel = minLevel;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= _minLevel;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }
        var message = formatter(state, exception);
        var formatted = WorkerDiagnostics.FormatLine(logLevel, message, exception);
        lock (_lock)
        {
            try
            {
                _writer.WriteLine(formatted);
                _writer.Flush();
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
