namespace MailStorage;

internal sealed record FileLoggerOptions
{
    public const int DefaultMaxFileSizeBytes = 5 * 1024 * 1024;
    public const int DefaultRetainedFileCount = 5;

    public int MaxFileSizeBytes { get; init; } = DefaultMaxFileSizeBytes;
    public int RetainedFileCount { get; init; } = DefaultRetainedFileCount;
}
