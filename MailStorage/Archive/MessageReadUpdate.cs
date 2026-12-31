namespace MailStorage;

internal sealed record MessageReadUpdate(IReadOnlyList<long>? MessageIds, bool IsRead);
