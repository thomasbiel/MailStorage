namespace MailStorage;

internal sealed record ValidatedAccount(
    string DisplayName,
    string AccountType,
    string? Pop3Host,
    int? Pop3Port,
    string? Pop3SocketOptions,
    string? Pop3UserName,
    string? Pop3MailboxKey,
    string? SmtpHost,
    int? SmtpPort,
    string? SmtpSocketOptions,
    int? Pop3RetentionMonths = null,
    int? Pop3PollIntervalMinutes = null);
