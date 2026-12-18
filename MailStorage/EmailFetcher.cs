using System.Security.Cryptography;
using System.Text;
using MailKit.Net.Pop3;
using Microsoft.Extensions.Options;

namespace MailStorage;

public class EmailFetcher(
    IOptions<EmailFetcherOptions> options,
    IHostEnvironment environment,
    ILogger<EmailFetcher> logger) : BackgroundService
{
    private const string MessageFileExtension = ".eml";
    private const string TemporaryFileExtension = ".tmp";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            logger.LogInformation("POP3 fetching is disabled until a server is configured.");
            return;
        }

        var storagePath = Path.GetFullPath(settings.StoragePath, environment.ContentRootPath);
        var mailboxId = HashText($"{settings.Host.ToLowerInvariant()}\n{settings.Port}\n{settings.UserName}");
        var mailboxPath = Path.Combine(storagePath, mailboxId);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var savedCount = await FetchAsync(settings, mailboxPath, stoppingToken);
                logger.LogInformation("POP3 fetch completed. Saved {MessageCount} new messages.", savedCount);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "POP3 fetch failed. Retrying in {PollInterval}.", settings.PollInterval);
            }

            await Task.Delay(settings.PollInterval, stoppingToken);
        }
    }

    private static async Task<int> FetchAsync(
        EmailFetcherOptions settings,
        string mailboxPath,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(mailboxPath);
        await using var client = new Pop3Client();
        await client.ConnectAsync(
            settings.Host,
            settings.Port,
            settings.SocketOptions,
            cancellationToken);

        await client.AuthenticateAsync(settings.UserName, settings.Password, cancellationToken);

        var messageUids = client.SupportsUids ? await client.GetMessageUidsAsync(cancellationToken) : null;
        var savedCount = 0;
        for (var index = 0; index < client.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var messagePath = messageUids is null
                ? null
                : Path.Combine(mailboxPath, $"uid-{HashText(messageUids[index])}{MessageFileExtension}");

            if (File.Exists(messagePath))
            {
                continue;
            }

            await using var message = await client.GetStreamAsync(index, cancellationToken: cancellationToken);
            if (await SaveMessageAsync(
                    message,
                    mailboxPath,
                    messagePath,
                    cancellationToken))
            {
                savedCount++;
            }
        }

        await client.DisconnectAsync(quit: true, cancellationToken);
        return savedCount;
    }

    private static async Task<bool> SaveMessageAsync(
        Stream message,
        string mailboxPath,
        string? messagePath,
        CancellationToken cancellationToken)
    {
        var temporaryPath = Path.Combine(mailboxPath, $"{Guid.NewGuid():N}{TemporaryFileExtension}");
        try
        {
            await using (var file = new FileStream(temporaryPath, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous
            }))
            {
                await message.CopyToAsync(file, cancellationToken);
                if (messagePath is null)
                {
                    file.Position = 0;
                    var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
                    messagePath = Path.Combine(mailboxPath, $"content-{hash}{MessageFileExtension}");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, messagePath);
            return true;
        }
        catch (IOException) when (File.Exists(messagePath))
        {
            return false;
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    private static string HashText(string value)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
