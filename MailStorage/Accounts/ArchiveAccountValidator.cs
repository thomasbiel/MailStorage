namespace MailStorage;

internal static class ArchiveAccountValidator
{
    private const int MaxNameLength = 255;
    private const int MinPort = 1;
    private const int MaxPort = 65535;
    private const int DefaultPop3Port = 995;
    private const int DefaultSmtpPort = 587;
    internal const int DefaultPop3RetentionMonths = 3;
    internal const int DisabledPop3Retention = 0;
    internal const int DefaultPop3PollIntervalMinutes = 15;
    private const int MinPop3PollIntervalMinutes = 1;
    private const int MaxPop3RetentionMonths = 1200;

    public static ValidatedAccount? Validate(ArchiveAccountInput? input)
    {
        if (input is null) return null;

        var displayName = input.DisplayName?.Trim();
        if (!IsValidText(displayName, MaxNameLength)) return null;

        var accountType = input.AccountType?.Trim().ToLowerInvariant();
        if (accountType is not ("pop3" or "archive")) return null;

        if (accountType == "archive")
        {
            return new ValidatedAccount(
                displayName!,
                accountType,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null);
        }

        if (input.Pop3RetentionMonths is < DisabledPop3Retention or > MaxPop3RetentionMonths) return null;
        if (input.Pop3PollIntervalMinutes is < MinPop3PollIntervalMinutes) return null;

        var pop3Host = input.Pop3Host?.Trim();
        if (!IsValidHost(pop3Host)) return null;

        var pop3Port = input.Pop3Port ?? DefaultPop3Port;
        if (pop3Port is < MinPort or > MaxPort) return null;

        var pop3Socket = string.IsNullOrWhiteSpace(input.Pop3SocketOptions)
            ? AccountSocketOptions.DefaultPop3
            : input.Pop3SocketOptions.Trim();
        if (!AccountSocketOptions.IsSupported(pop3Socket)) return null;

        var pop3UserName = input.Pop3UserName?.Trim();
        if (!IsValidText(pop3UserName, MaxNameLength)) return null;

        string? smtpHost = null;
        int? smtpPort = null;
        string? smtpSocket = null;
        if (!string.IsNullOrWhiteSpace(input.SmtpHost))
        {
            smtpHost = input.SmtpHost.Trim();
            if (!IsValidHost(smtpHost)) return null;

            smtpPort = input.SmtpPort ?? DefaultSmtpPort;
            if (smtpPort is < MinPort or > MaxPort) return null;

            smtpSocket = string.IsNullOrWhiteSpace(input.SmtpSocketOptions)
                ? AccountSocketOptions.DefaultSmtp
                : input.SmtpSocketOptions.Trim();
            if (!AccountSocketOptions.IsSupported(smtpSocket)) return null;
        }

        return new ValidatedAccount(
            displayName!,
            accountType,
            pop3Host,
            pop3Port,
            pop3Socket,
            pop3UserName,
            Pop3FileArchive.ComputeMailboxKey(pop3Host!, pop3Port, pop3UserName!),
            smtpHost,
            smtpPort,
            smtpSocket,
            input.Pop3RetentionMonths,
            input.Pop3PollIntervalMinutes);
    }

    private static bool IsValidText(string? value, int maxLength)
    {
        return !string.IsNullOrEmpty(value) && value.Length <= maxLength && !value.Any(char.IsControl);
    }

    private static bool IsValidHost(string? value)
    {
        return IsValidText(value, MaxNameLength) && !value!.Any(char.IsWhiteSpace);
    }
}
