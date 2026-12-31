using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class Pop3ServerRetentionWorkerTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    private DirectoryInfo directory = null!;

    [SetUp]
    public void Create_Test_Directory()
    {
        this.directory = Directory.CreateTempSubdirectory("mailstorage-pop3-retention-");
    }

    [TearDown]
    public void Remove_Test_Directory()
    {
        this.directory.Delete(recursive: true);
    }

    [Test]
    public async Task Archives_And_Deletes_Only_Expired_Mail([Values] bool supportsTop)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var fixture = new FixturePop3Server(
            listener,
            [
                Message("Old arrival", "Sun, 14 Jun 2026 12:00:00 +0000", "Fri, 13 Mar 2026 12:00:00 +0000"),
                Message("Recent arrival", "Sun, 15 Feb 2026 10:00:00 +0000", "Fri, 15 May 2026 10:00:00 +0000"),
                Message("At cutoff", "Sun, 15 Mar 2026 12:00:00 +0000"),
                Message("No date"),
                Message("Old sent date", "Sun, 15 Feb 2026 12:00:00 +0000")
            ],
            supportsUids: true,
            supportsTop);

        var notifier = new ArchiveChangeNotifier();
        using var subscription = notifier.Subscribe();
        var (worker, database) = this.CreateWorker(listener, notifier: notifier);
        using (worker)
        {
            var exchange = fixture.ServeAsync(timeout.Token);
            Assert.That(await worker.RunOnceAsync(Now, timeout.Token), Is.EqualTo(2));
            var commands = (await exchange).ToList();
            var archive = new ArchiveQueries(database);
            var messages = archive.ListMessages(new ArchiveListQuery()).Messages;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(commands.Where(command => command.StartsWith("DELE") || command == "QUIT"),
                    Is.EqualTo(new[] { "DELE 1", "DELE 5", "QUIT" }));
                Assert.That(commands.IndexOf("RETR 1"), Is.LessThan(commands.IndexOf("DELE 1")));
                Assert.That(messages.Select(message => message.Subject),
                    Is.EquivalentTo(new[] { "Old arrival", "Old sent date" }));
                Assert.That(messages.All(message => archive.GetOriginal(message.Id) is { Length: > 0 }), Is.True);
            }

            await subscription.WaitForMessagesChangedAsync(timeout.Token);
        }
    }

    [Test]
    public async Task Abandons_Pending_Deletions_When_The_Server_Rejects_A_Delete()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        const string oldDate = "Sun, 15 Feb 2026 12:00:00 +0000";
        var fixture = new FixturePop3Server(
            listener,
            [Message("First", oldDate), Message("Second", oldDate)],
            supportsUids: false,
            supportsTop: true,
            rejectedDelete: 2);

        var (worker, database) = this.CreateWorker(listener);
        using (worker)
        {
            var exchange = fixture.ServeAsync(timeout.Token);
            Assert.That(await worker.RunOnceAsync(Now, timeout.Token), Is.Zero);
            Assert.That((await exchange).Where(command => command.StartsWith("DELE") || command == "QUIT"),
                Is.EqualTo(new[] { "DELE 1", "DELE 2" }));
            Assert.That(new ArchiveQueries(database).ListMessages(new ArchiveListQuery()).Total, Is.EqualTo(2));
        }
    }

    [Test]
    public async Task Skips_Server_Cleanup_When_Disabled([Values] bool pauseAll)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var (worker, _) = this.CreateWorker(listener, enabled: !pauseAll, months: pauseAll ? 3 : 0);
        using (worker)
        {
            Assert.That(await worker.RunOnceAsync(Now, timeout.Token), Is.Zero);
            Assert.That(listener.Pending(), Is.False);
        }
    }

    private (Pop3ServerRetentionWorker Worker, ArchiveDatabase Database) CreateWorker(
        TcpListener listener,
        bool enabled = true,
        int months = 3,
        ArchiveChangeNotifier? notifier = null)
    {
        var database = new ArchiveDatabase(Path.Combine(this.directory.FullName, "archive.sqlite"));
        var accounts = new ArchiveAccountStore(database);
        var (status, _) = accounts.Create(new ArchiveAccountInput(
            "Fixture",
            "pop3",
            IPAddress.Loopback.ToString(),
            ((IPEndPoint)listener.LocalEndpoint).Port,
            "None",
            "fixture",
            null,
            null,
            null,
            months));

        Assert.That(status, Is.EqualTo(ArchiveAccountSaveStatus.Saved));
        return (new Pop3ServerRetentionWorker(
            Options.Create(new EmailFetcherOptions { Enabled = enabled }),
            accounts,
            database,
            new Pop3Connection(new FixturePop3CredentialStore()),
            NullLogger<Pop3ServerRetentionWorker>.Instance,
            notifier ?? new ArchiveChangeNotifier()), database);
    }

    private static string Message(string subject, string? date = null, string? received = null)
    {
        var dateHeader = date is null ? string.Empty : $"Date: {date}\r\n";
        var receivedHeader = received is null ? string.Empty : $"Received: from sender by fixture; {received}\r\n";
        return $"Subject: {subject}\r\n{dateHeader}{receivedHeader}\r\nExample message.";
    }
}
