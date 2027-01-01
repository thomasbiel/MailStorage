using Microsoft.Extensions.Logging;

namespace MailStorage;

internal sealed class FileLoggerProvider : ILoggerProvider
{
    internal const string DefaultLogFileName = "mailstorage.log";
    private readonly FileLogWriter writer;

    public FileLoggerProvider(string logFilePath, FileLoggerOptions? options = null)
    {
        this.writer = new FileLogWriter(logFilePath, options ?? new FileLoggerOptions());
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new FileLogger(categoryName, this.writer);
    }

    public void Dispose()
    {
        this.writer.Dispose();
    }
}
