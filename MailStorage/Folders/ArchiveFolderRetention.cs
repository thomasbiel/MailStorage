namespace MailStorage;

internal sealed record ArchiveFolderRetention(int? RetentionDays)
{
    public const int MaxDays = 36500;

    public bool IsValid()
    {
        return this.RetentionDays is null or > 0 and <= MaxDays;
    }
}
