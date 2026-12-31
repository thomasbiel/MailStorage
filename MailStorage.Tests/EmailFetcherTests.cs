using System.Net;
using System.Net.Sockets;
using MailKit.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class EmailFetcherTests
{
    [Test]
    public async Task Fetches_Each_Account_Only_When_Its_Saved_Interval_Is_Due()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-pop3-schedule-");
        try
        {
            await VerifyAccountScheduleAsync(directory.FullName);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static async Task VerifyAccountScheduleAsync(string storagePath)
    {
        using var frequentListener = new TcpListener(IPAddress.Loopback, 0);
        using var occasionalListener = new TcpListener(IPAddress.Loopback, 0);
        frequentListener.Start();
        occasionalListener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var database = new ArchiveDatabase(Path.Combine(storagePath, "archive.sqlite"));
        var accounts = new ArchiveAccountStore(database);
        var frequent = CreateAccountInput("Frequent", frequentListener, 5);
        var occasional = CreateAccountInput("Occasional", occasionalListener, 30);
        var frequentId = accounts.Create(frequent).Account!.Id;
        var occasionalId = accounts.Create(occasional).Account!.Id;
        var now = DateTimeOffset.UtcNow;
        var lastFetchAt = now.AddMinutes(-5);
        accounts.UpdateFetchStatus(frequentId, "Previous fetch", lastFetchAt);
        accounts.UpdateFetchStatus(occasionalId, "Previous fetch", lastFetchAt);
        using var fetcher = new EmailFetcher(
            Options.Create(new EmailFetcherOptions()),
            new Pop3Connection(new FixturePop3CredentialStore()),
            database,
            accounts,
            NullLogger<EmailFetcher>.Instance,
            new ArchiveChangeNotifier());

        var frequentPoll = new FixturePop3Server(frequentListener, [], supportsUids: true).ServeAsync(timeout.Token);
        await fetcher.RunOnceAsync(now, timeout.Token);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await frequentPoll, Is.EqualTo(new[] { "QUIT" }));
            Assert.That(accounts.GetAccount(frequentId)!.LastFetchStatus, Is.EqualTo("OK"));
            Assert.That(accounts.GetAccount(occasionalId)!.LastFetchStatus, Is.EqualTo("Previous fetch"));
            Assert.That(occasionalListener.Pending(), Is.False);
        }

        accounts.Update(occasionalId, occasional with { Pop3PollIntervalMinutes = 5 });
        var occasionalPoll = new FixturePop3Server(occasionalListener, [], supportsUids: true).ServeAsync(timeout.Token);
        await fetcher.RunOnceAsync(now, timeout.Token);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await occasionalPoll, Is.EqualTo(new[] { "QUIT" }));
            Assert.That(accounts.GetAccount(occasionalId)!.LastFetchStatus, Is.EqualTo("OK"));
            Assert.That(frequentListener.Pending(), Is.False);
        }
    }

    private static ArchiveAccountInput CreateAccountInput(string name, TcpListener listener, int intervalMinutes)
    {
        return new ArchiveAccountInput(
            name,
            "pop3",
            IPAddress.Loopback.ToString(),
            ((IPEndPoint)listener.LocalEndpoint).Port,
            nameof(SecureSocketOptions.None),
            name,
            null,
            null,
            null,
            Pop3PollIntervalMinutes: intervalMinutes);
    }
}
