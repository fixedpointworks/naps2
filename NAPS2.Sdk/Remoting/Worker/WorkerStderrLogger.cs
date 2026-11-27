using Microsoft.Extensions.Logging;

namespace NAPS2.Remoting.Worker;

internal sealed class WorkerStderrLogger(TextWriter writer) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Debug and < LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel)) return;
        var message = formatter(state, exception);
        writer.WriteLine(exception == null ? $"{logLevel}: {message}" : $"{logLevel}: {message}{Environment.NewLine}{exception}");
    }
}
