using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class ArchiveChangeNotifierTests
{
    [Test]
    public async Task Notifies_Active_Subscribers()
    {
        var notifier = new ArchiveChangeNotifier();
        using var subscription = notifier.Subscribe();

        notifier.NotifyMessagesChanged();

        await subscription.WaitForMessagesChangedAsync(CancellationToken.None);
    }

    [Test]
    public async Task Removes_Disposed_Subscriptions()
    {
        var notifier = new ArchiveChangeNotifier();
        var subscription = notifier.Subscribe();
        subscription.Dispose();

        notifier.NotifyMessagesChanged();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => subscription.WaitForMessagesChangedAsync(CancellationToken.None));
    }

    [Test]
    public async Task Notifies_After_Fetching_New_Mail()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-events-");
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var database = new ArchiveDatabase(Path.Combine(directory.FullName, "archive.sqlite"));
            var accounts = new ArchiveAccountStore(database);
            accounts.Create(new ArchiveAccountInput(
                "Privat",
                "pop3",
                IPAddress.Loopback.ToString(),
                ((IPEndPoint)listener.LocalEndpoint).Port,
                "None",
                "fixture",
                null,
                null,
                null));
            var notifier = new ArchiveChangeNotifier();
            using var subscription = notifier.Subscribe();
            using var fetcher = new EmailFetcher(
                Options.Create(new EmailFetcherOptions()),
                new Pop3Connection(new FixturePop3CredentialStore()),
                database,
                accounts,
                NullLogger<EmailFetcher>.Instance,
                notifier);
            var server = new FixturePop3Server(listener, ["Subject: Neu\r\n\r\nText\r\n"], supportsUids: true);
            var poll = server.ServeAsync(timeout.Token);

            await fetcher.RunOnceAsync(DateTimeOffset.UtcNow, timeout.Token);

            Assert.That(await poll, Is.EqualTo(new[] { "RETR 1", "QUIT" }));
            await subscription.WaitForMessagesChangedAsync(timeout.Token);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
