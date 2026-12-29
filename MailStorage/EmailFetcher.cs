using Microsoft.Extensions.Options;

namespace MailStorage;

internal sealed class EmailFetcher(
    IOptions<EmailFetcherOptions> options,
    IHostEnvironment environment,
    Pop3Connection connection,
    ArchiveDatabase database,
    ILogger<EmailFetcher> logger) : BackgroundService
{
    private readonly IOptions<EmailFetcherOptions> options = options;
    private readonly IHostEnvironment environment = environment;
    private readonly Pop3Connection connection = connection;
    private readonly ArchiveDatabase database = database;
    private readonly ILogger<EmailFetcher> logger = logger;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = this.options.Value;
        if (!settings.Enabled || !settings.IsConfigured)
        {
            this.logger.LogInformation("POP3 fetching is disabled.");
            return;
        }

        var storagePath = settings.ResolveStoragePath(this.environment.ContentRootPath);
        var archive = new Pop3FileArchive(storagePath, settings);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var savedCount = await this.FetchAsync(settings, archive, stoppingToken);
                this.logger.LogInformation("POP3 fetch completed. Saved {MessageCount} new messages.", savedCount);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                this.logger.LogError(
                    exception,
                    "POP3 fetch failed. Retrying in {PollInterval}.",
                    settings.PollInterval);
            }

            await Task.Delay(settings.PollInterval, stoppingToken);
        }
    }

    internal async Task<int> FetchAsync(
        EmailFetcherOptions settings,
        Pop3FileArchive archive,
        CancellationToken cancellationToken)
    {
        archive.EnsureDirectoryExists();
        await using var client = await this.connection.OpenAsync(settings, cancellationToken);
        using var archiveConnection = this.database.OpenConnection();
        var inbox = new Pop3ArchiveWriter(archiveConnection, archive.MailboxKey, settings.UserName);

        var messageUids = client.SupportsUids ? await client.GetMessageUidsAsync(cancellationToken) : null;
        var savedCount = 0;
        for (var index = 0; index < client.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var uid = messageUids?[index];
            if (uid is not null && inbox.ContainsUid(uid))
            {
                continue;
            }

            var path = archive.FindByUid(uid);
            if (path is null)
            {
                await using var message = await client.GetStreamAsync(index, cancellationToken: cancellationToken);
                path = await archive.SaveMessageAsync(message, uid, cancellationToken);
            }

            var mime = await File.ReadAllBytesAsync(path, cancellationToken);
            if (inbox.SaveMessage(
                mime,
                uid,
                File.GetLastWriteTimeUtc(path),
                cancellationToken))
            {
                savedCount++;
            }
        }

        await client.DisconnectAsync(quit: true, cancellationToken);
        return savedCount;
    }
}
