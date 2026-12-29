namespace MailStorage;

internal sealed class ArchiveListQuery
{
    public string? Flag { get; init; }
    public string? Search { get; init; }
    public string? Sort { get; init; }
    public string? Direction { get; init; }
    public int? Offset { get; init; }
    public bool? Trash { get; init; }
}
