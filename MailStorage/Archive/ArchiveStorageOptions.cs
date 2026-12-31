namespace MailStorage;

public sealed class ArchiveStorageOptions
{
    private const string DefaultStoragePath = "MailArchive";

    public string StoragePath { get; init; } = DefaultStoragePath;

    public string ResolveStoragePath(string contentRootPath)
    {
        return Path.IsPathFullyQualified(this.StoragePath)
            ? this.StoragePath
            : Path.GetFullPath(this.StoragePath, contentRootPath);
    }
}
