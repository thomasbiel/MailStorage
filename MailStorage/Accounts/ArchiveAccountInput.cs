namespace MailStorage;

internal sealed record ArchiveAccountInput(
    string? DisplayName,
    string? AccountType,
    string? Pop3Host,
    int? Pop3Port,
    string? Pop3SocketOptions,
    string? Pop3UserName,
    string? SmtpHost,
    int? SmtpPort,
    string? SmtpSocketOptions,
    int? Pop3RetentionMonths = null,
    int? Pop3PollIntervalMinutes = null);
