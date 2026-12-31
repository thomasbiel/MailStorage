using System.Globalization;
using MailKit.Net.Pop3;
using Microsoft.Extensions.Options;

namespace MailStorage;

internal sealed class EmailFetcher(
    IOptions<EmailFetcherOptions> options,
    Pop3Connection connection,
    ArchiveDatabase database,
    ArchiveAccountStore accounts,
    ILogger<EmailFetcher> logger,
    ArchiveChangeNotifier notifier) : BackgroundService
{
    private static readonly TimeSpan ScheduleCheckInterval = TimeSpan.FromSeconds(10);
    private readonly IOptions<EmailFetcherOptions> options = options;
    private readonly Pop3Connection connection = connection;
    private readonly ArchiveDatabase database = database;
    private readonly ArchiveAccountStore accounts = accounts;
    private readonly ILogger<EmailFetcher> logger = logger;
    private readonly ArchiveChangeNotifier notifier = notifier;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!this.options.Value.Enabled)
        {
            this.logger.LogInformation("POP3 fetching is disabled.");
            return;
        }

        using var timer = new PeriodicTimer(ScheduleCheckInterval);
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
                this.logger.LogError(exception, "POP3 fetch scheduling failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task RunOnceAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var account in this.accounts.GetFetchAccounts())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var interval = TimeSpan.FromMinutes(
                account.Pop3PollIntervalMinutes ?? ArchiveAccountValidator.DefaultPop3PollIntervalMinutes);
            if (DateTimeOffset.TryParse(
                    account.LastFetchAt,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out var lastFetchAt) &&
                now - lastFetchAt < interval)
            {
                continue;
            }

            await this.FetchAccountAsync(account, interval, cancellationToken);
        }
    }

    private async Task FetchAccountAsync(ArchiveAccount account, TimeSpan interval, CancellationToken cancellationToken)
    {
        var settings = account.GetPop3Settings();
        var archive = new Pop3FileArchive(this.database.StorageDirectory, settings);
        string status;
        try
        {
            var savedCount = await this.FetchAsync(settings, archive, cancellationToken);
            status = "OK";
            this.logger.LogInformation(
                "POP3 fetch completed for {Account}. Saved {MessageCount} new messages.",
                account.DisplayName,
                savedCount);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            status = exception.Message;
            this.logger.LogError(
                exception,
                "POP3 fetch failed for {Account}. Retrying in {PollInterval}.",
                account.DisplayName,
                interval);
        }

        this.accounts.UpdateFetchStatus(account.Id, status, DateTimeOffset.UtcNow);
    }

    internal Task<int> FetchAsync(
        Pop3ConnectionSettings settings,
        Pop3FileArchive archive,
        CancellationToken cancellationToken)
    {
        return this.connection.WithMailboxAsync(
            settings,
            client => this.FetchMessagesAsync(
                client,
                settings.UserName,
                archive,
                cancellationToken),
            cancellationToken);
    }

    private async Task<int> FetchMessagesAsync(
        Pop3Client client,
        string userName,
        Pop3FileArchive archive,
        CancellationToken cancellationToken)
    {
        using var archiveConnection = this.database.OpenConnection();
        var writer = new Pop3ArchiveWriter(archiveConnection, archive.MailboxKey, userName);
        var importer = new Pop3MessageImporter(archive, writer);

        var messageUids = client.SupportsUids ? await client.GetMessageUidsAsync(cancellationToken) : null;
        var savedCount = 0;
        try
        {
            for (var index = 0; index < client.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await importer.ImportAsync(
                    client,
                    index,
                    messageUids?[index],
                    cancellationToken))
                {
                    savedCount++;
                }
            }

            await client.DisconnectAsync(quit: true, cancellationToken);
            return savedCount;
        }
        finally
        {
            if (savedCount > 0)
            {
                this.notifier.NotifyMessagesChanged();
            }
        }
    }
}
