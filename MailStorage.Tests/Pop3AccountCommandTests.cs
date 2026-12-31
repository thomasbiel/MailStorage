using System.Net;
using System.Net.Sockets;
using MailKit.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class Pop3AccountCommandTests
{
    private static readonly string[] FixtureMessages =
    [
        "Subject: Spool example\r\n\r\nFirst body",
        "Subject: fixture\r\n\r\nmessage body"
    ];

    [Test]
    public async Task Probe_Retrieves_One_Message_Without_Sending_Delete()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-pop3-probe-");
        try
        {
            await ProbeAccountAsync(directory.FullName);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static async Task ProbeAccountAsync(string storagePath)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var fixture = new FixturePop3Server(listener, FixtureMessages, supportsUids: false).ServeAsync(timeout.Token);
        var accounts = new ArchiveAccountStore(new ArchiveDatabase(Path.Combine(storagePath, "archive.sqlite")));
        var created = accounts.Create(new ArchiveAccountInput(
            "Fixture",
            "pop3",
            IPAddress.Loopback.ToString(),
            ((IPEndPoint)listener.LocalEndpoint).Port,
            nameof(SecureSocketOptions.None),
            "fixture",
            null,
            null,
            null));

        Assert.That(created.Status, Is.EqualTo(ArchiveAccountSaveStatus.Saved));
        var store = new FixturePop3CredentialStore();
        var command = new Pop3AccountCommand(store, new Pop3Connection(store), accounts);
        using var output = new StringWriter();
        using var errors = new StringWriter();
        var exitCode = await command.RunAsync(Pop3AccountCommand.TestConnection, output, errors);
        var commands = await fixture;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(exitCode, Is.Zero, errors.ToString());
            Assert.That(output.ToString(), Does.Contain("eine Nachricht testweise gelesen"));
            Assert.That(output.ToString(), Does.Not.Contain("fixture-password"));
            Assert.That(commands, Is.EqualTo(new[] { "RETR 2", "QUIT" }));
        }
    }

    [Test]
    public async Task Waits_For_The_Active_Mailbox_Session_And_Cancels_Queued_Work()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var queuedCancellation = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var fixture = new FixturePop3Server(listener, FixtureMessages, supportsUids: true).ServeAsync(timeout.Token);
        var settings = new Pop3ConnectionSettings
        {
            Host = IPAddress.Loopback.ToString(),
            Port = ((IPEndPoint)listener.LocalEndpoint).Port,
            SocketOptions = SecureSocketOptions.None,
            UserName = "fixture"
        };
        var connection = new Pop3Connection(new FixturePop3CredentialStore());
        var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = connection.WithMailboxAsync(settings, async client =>
        {
            connected.SetResult();
            await release.Task.WaitAsync(timeout.Token);
            await client.DisconnectAsync(quit: true, timeout.Token);
            return 0;
        }, timeout.Token);

        try
        {
            await connected.Task.WaitAsync(timeout.Token);
            var queued = connection.WithMailboxAsync(
                settings,
                _ => Task.FromResult(0),
                queuedCancellation.Token);

            Assert.That(queued.IsCompleted, Is.False);
            queuedCancellation.Cancel();
            Assert.That(async () => { await queued; }, Throws.InstanceOf<OperationCanceledException>());
            Assert.That(listener.Pending(), Is.False);
        }
        finally
        {
            release.TrySetResult();
            await first;
            await fixture;
        }
    }

    [Test]
    public async Task Fetch_Archives_New_And_Previously_Spooled_Mail_In_The_Inbox_Without_Deleting_Or_Duplicating()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-pop3-inbox-");
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var settings = new Pop3ConnectionSettings
            {
                Host = "127.0.0.1",
                Port = ((IPEndPoint)listener.LocalEndpoint).Port,
                SocketOptions = SecureSocketOptions.None,
                UserName = "fixture"
            };

            var spool = new Pop3FileArchive(directory.FullName, settings);
            spool.EnsureDirectoryExists();
            using var previouslyFetched = new MemoryStream("Subject: Recovered from spool\r\n\r\nExample\r\n"u8.ToArray());
            await spool.SaveMessageAsync(previouslyFetched, "fixture-1", timeout.Token);

            var database = new ArchiveDatabase(Path.Combine(directory.FullName, "archive.sqlite"));
            var fetcher = new EmailFetcher(
                Options.Create(new EmailFetcherOptions()),
                new Pop3Connection(new FixturePop3CredentialStore()),
                database,
                new ArchiveAccountStore(database),
                NullLogger<EmailFetcher>.Instance,
                new ArchiveChangeNotifier());

            var server = new FixturePop3Server(listener, FixtureMessages, supportsUids: true);
            var firstPoll = server.ServeAsync(timeout.Token);
            Assert.That(await fetcher.FetchAsync(settings, spool, timeout.Token), Is.EqualTo(2));
            Assert.That(await firstPoll, Is.EqualTo(new[] { "RETR 2", "QUIT" }));

            var secondPoll = server.ServeAsync(timeout.Token);
            Assert.That(await fetcher.FetchAsync(settings, spool, timeout.Token), Is.Zero);
            Assert.That(await secondPoll, Is.EqualTo(new[] { "QUIT" }));

            var archive = new ArchiveQueries(database);
            var inbox = archive.ListMessages(new ArchiveListQuery { Folder = ArchiveFolderName.Inbox });
            using (Assert.EnterMultipleScope())
            {
                Assert.That(inbox.Total, Is.EqualTo(2));
                Assert.That(inbox.Messages.Select(message => message.Subject),
                    Is.EquivalentTo(new[] { "fixture", "Recovered from spool" }));
                Assert.That(inbox.Messages.All(message => archive.GetOriginal(message.Id) is { Length: > 0 }), Is.True);
                Assert.That(inbox.Messages.All(message => archive.GetMessage(message.Id)!.Folder == ArchiveFolderName.Inbox), Is.True);
            }
        }
        finally
        {
            foreach (var mailbox in directory.EnumerateDirectories())
            {
                foreach (var file in mailbox.EnumerateFiles())
                {
                    file.Delete();
                }

                mailbox.Delete();
            }

            foreach (var file in directory.EnumerateFiles())
            {
                file.Delete();
            }

            directory.Delete();
        }
    }
}
