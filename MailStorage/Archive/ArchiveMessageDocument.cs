namespace MailStorage;

internal sealed record ArchiveMessageDocument(string Subject, string BodyText, byte[]? Mime);
