namespace MailStorage;

internal sealed record ArchiveFolderName(string? Name)
{
    public const string Inbox = "Inbox";
    public const string Trash = "Papierkorb";
    public const string Sent = "Gesendet";
    private const int MaxNameLength = 255;

    public string? GetValidName()
    {
        var name = this.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength || name.Any(char.IsControl) ||
            string.Equals(name, "Alle Nachrichten", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return name;
    }
}
