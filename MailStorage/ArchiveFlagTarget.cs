namespace MailStorage;

internal sealed record ArchiveFlagTarget(long? TargetId, bool Trash = false);
