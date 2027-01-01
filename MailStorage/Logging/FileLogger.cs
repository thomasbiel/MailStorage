using Microsoft.Extensions.Logging;

namespace MailStorage;

internal sealed class FileLogger(string categoryName, FileLogWriter writer) : ILogger
{
    private readonly string categoryName = categoryName;
    private readonly FileLogWriter writer = writer;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        return null;
    }

    public bool IsEnabled(LogLevel logLevel)
    {
        return logLevel != LogLevel.None;
    }

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!this.IsEnabled(logLevel))
        {
            return;
        }

        this.writer.Write(logLevel, this.categoryName, eventId, formatter(state, exception), exception);
    }
}
