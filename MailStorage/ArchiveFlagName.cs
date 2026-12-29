namespace MailStorage;

internal sealed record ArchiveFlagName(string? Name)
{
    public const string Inbox = "Inbox";
    public const string Trash = "Papierkorb";
    private const int MaxNameLength = 255;

    public string? GetValidName()
    {
        var name = this.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength || name.Any(char.IsControl) ||
            string.Equals(name, "Alle Nachrichten", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, Inbox, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, Trash, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return name;
    }
}
