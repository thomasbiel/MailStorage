using MailKit.Net.Pop3;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Utils;

namespace MailStorage;

internal sealed class Pop3ServerRetentionWorker(
    IOptions<EmailFetcherOptions> options,
    ArchiveAccountStore accounts,
    ArchiveDatabase database,
    Pop3Connection connection,
    ILogger<Pop3ServerRetentionWorker> logger,
    ArchiveChangeNotifier notifier) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private readonly IOptions<EmailFetcherOptions> options = options;
    private readonly ArchiveAccountStore accounts = accounts;
    private readonly ArchiveDatabase database = database;
    private readonly Pop3Connection connection = connection;
    private readonly ILogger<Pop3ServerRetentionWorker> logger = logger;
    private readonly ArchiveChangeNotifier notifier = notifier;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!this.options.Value.Enabled) return;

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await this.RunOnceAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                this.logger.LogError(exception, "POP3 server retention pass failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task<int> RunOnceAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var options = this.options.Value;
        if (!options.Enabled) return 0;

        var count = 0;
        foreach (var account in this.accounts.GetFetchAccounts())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (account.Pop3RetentionMonths is not { } months) continue;

            try
            {
                var cutoff = now.ToUniversalTime().AddMonths(-months);
                var settings = account.GetPop3Settings();
                var files = new Pop3FileArchive(this.database.StorageDirectory, settings);
                var deleted = await this.connection.WithMailboxAsync(
                    settings,
                    client => this.CleanMailboxAsync(
                        client,
                        account,
                        files,
                        cutoff,
                        cancellationToken),
                    cancellationToken);

                count += deleted;
                if (deleted > 0)
                {
                    this.logger.LogInformation(
                        "POP3 retention requested deletion of {MessageCount} expired messages for account {AccountId}.",
                        deleted,
                        account.Id);
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                this.logger.LogError(exception, "POP3 server retention failed for account {AccountId}.", account.Id);
            }
        }

        return count;
    }

    private async Task<int> CleanMailboxAsync(
        Pop3Client client,
        ArchiveAccount account,
        Pop3FileArchive files,
        DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        var archivedMessages = false;
        try
        {
            using var archiveConnection = this.database.OpenConnection();
            var writer = new Pop3ArchiveWriter(archiveConnection, files.MailboxKey, account.Pop3UserName!);
            var importer = new Pop3MessageImporter(files, writer);
            var uids = client.SupportsUids ? await client.GetMessageUidsAsync(cancellationToken) : null;
            var messageCount = client.Count;
            var markedCount = 0;
            for (var index = 0; index < messageCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var receivedAt = await ReadMessageDateAsync(client, index, cancellationToken);
                if (receivedAt is null || receivedAt >= cutoff) continue;

                if (await importer.ImportAsync(
                    client,
                    index,
                    uids?[index],
                    cancellationToken))
                {
                    archivedMessages = true;
                }

                await client.DeleteMessageAsync(index, cancellationToken);
                markedCount++;
            }

            if (markedCount > 0 && !this.RetentionStillApplies(account)) return 0;

            cancellationToken.ThrowIfCancellationRequested();
            await client.DisconnectAsync(quit: true, cancellationToken);
            return markedCount;
        }
        finally
        {
            if (archivedMessages)
            {
                this.notifier.NotifyMessagesChanged();
            }

            if (client.IsConnected)
            {
                await client.DisconnectAsync(quit: false, CancellationToken.None);
            }
        }
    }

    private bool RetentionStillApplies(ArchiveAccount account)
    {
        var current = this.accounts.GetAccount(account.Id);
        return current is { AccountType: "pop3" } &&
            current.Pop3Host == account.Pop3Host &&
            current.Pop3Port == account.Pop3Port &&
            current.Pop3UserName == account.Pop3UserName &&
            current.Pop3SocketOptions == account.Pop3SocketOptions &&
            current.Pop3RetentionMonths == account.Pop3RetentionMonths;
    }

    private static async Task<DateTimeOffset?> ReadMessageDateAsync(
        Pop3Client client,
        int index,
        CancellationToken cancellationToken)
    {
        if (client.Capabilities.Contains(Pop3Capability.Top))
        {
            try
            {
                var headers = await client.GetMessageHeadersAsync(index, cancellationToken);
                return ReadDate(headers);
            }
            catch (Pop3CommandException) when (client.IsConnected)
            {
                // Some servers advertise TOP but reject it. Read the original in that case.
            }
        }

        using var message = await client.GetMessageAsync(index, cancellationToken);
        return ReadDate(message.Headers);
    }

    private static DateTimeOffset? ReadDate(HeaderList headers)
    {
        var receivedAt = MailMetadata.ReadReceivedDate(headers);
        if (receivedAt is not null) return receivedAt;

        return headers[HeaderId.Date] is { } date && DateUtils.TryParse(date, out var sentAt) ? sentAt : null;
    }
}
