using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace MailStorage;

internal sealed class FileLogWriter : IDisposable
{
    private static readonly Encoding Utf8WithoutBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private readonly object gate = new();
    private readonly string logFilePath;
    private readonly string directoryPath;
    private readonly string fileNameWithoutExtension;
    private readonly string fileExtension;
    private readonly long maxFileSizeBytes;
    private readonly int retainedFileCount;
    private StreamWriter? writer;
    private long currentLength;
    private bool disposed;

    internal FileLogWriter(string logFilePath, FileLoggerOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logFilePath);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxFileSizeBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.RetainedFileCount, 1);
        this.logFilePath = Path.GetFullPath(logFilePath);
        this.directoryPath = Path.GetDirectoryName(this.logFilePath)
            ?? throw new ArgumentException("The log file path must include a directory.", nameof(logFilePath));
        this.fileNameWithoutExtension = Path.GetFileNameWithoutExtension(this.logFilePath);
        this.fileExtension = Path.GetExtension(this.logFilePath);
        this.maxFileSizeBytes = options.MaxFileSizeBytes;
        this.retainedFileCount = options.RetainedFileCount;
        Directory.CreateDirectory(this.directoryPath);
    }

    public void Write(
        LogLevel logLevel,
        string categoryName,
        EventId eventId,
        string message,
        Exception? exception)
    {
        var entry = FormatEntry(logLevel, categoryName, eventId, message, exception);
        lock (this.gate)
        {
            if (this.disposed)
            {
                return;
            }

            try
            {
                var entryBytes = Utf8WithoutBom.GetByteCount(entry);
                this.EnsureWriter();
                if (this.currentLength > 0 && this.currentLength + entryBytes > this.maxFileSizeBytes)
                {
                    this.Rotate();
                }

                this.writer!.Write(entry);
                this.currentLength += entryBytes;
            }
            catch (Exception caught) when (caught is IOException or UnauthorizedAccessException)
            {
                this.CloseWriter();
            }
        }
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            this.CloseWriter();
        }
    }

    private static string FormatEntry(
        LogLevel logLevel,
        string categoryName,
        EventId eventId,
        string message,
        Exception? exception)
    {
        var builder = new StringBuilder();
        builder.Append(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture))
            .Append(" [")
            .Append(logLevel)
            .Append("] ")
            .Append(categoryName);
        if (eventId.Id != 0 || !string.IsNullOrEmpty(eventId.Name))
        {
            builder.Append('[');
            if (!string.IsNullOrEmpty(eventId.Name))
            {
                builder.Append(eventId.Name).Append(' ');
            }

            builder.Append(eventId.Id).Append(']');
        }

        builder.Append(": ").Append(message);
        if (exception is not null)
        {
            builder.AppendLine().Append(exception);
        }

        builder.Append(Environment.NewLine);
        return builder.ToString();
    }

    private void EnsureWriter()
    {
        if (this.writer is not null)
        {
            return;
        }

        var stream = new FileStream(
            this.logFilePath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 4096,
            FileOptions.SequentialScan);
        this.currentLength = stream.Length;
        this.writer = new StreamWriter(stream, Utf8WithoutBom) { AutoFlush = true };
    }

    private void Rotate()
    {
        this.CloseWriter();
        var oldestPath = this.GetArchivePath(this.retainedFileCount);
        if (File.Exists(oldestPath))
        {
            File.Delete(oldestPath);
        }

        for (var index = this.retainedFileCount - 1; index >= 1; index--)
        {
            var sourcePath = this.GetArchivePath(index);
            if (File.Exists(sourcePath))
            {
                File.Move(sourcePath, this.GetArchivePath(index + 1));
            }
        }

        if (File.Exists(this.logFilePath))
        {
            File.Move(this.logFilePath, this.GetArchivePath(1));
        }

        this.EnsureWriter();
    }

    private string GetArchivePath(int index)
    {
        return Path.Combine(
            this.directoryPath,
            $"{this.fileNameWithoutExtension}.{index}{this.fileExtension}");
    }

    private void CloseWriter()
    {
        this.writer?.Dispose();
        this.writer = null;
        this.currentLength = 0;
    }
}
