using System.Net;
using System.Net.Sockets;
using System.Text;
using MailKit.Security;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class Pop3AccountCommandTests
{
    [Test]
    public async Task Probe_Retrieves_One_Message_Without_Sending_Delete()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var fixture = ServeMailboxAsync(listener, timeout.Token);
        var settings = Options.Create(new EmailFetcherOptions
        {
            Host = "127.0.0.1",
            Port = ((IPEndPoint)listener.LocalEndpoint).Port,
            SocketOptions = SecureSocketOptions.None,
            UserName = "fixture"
        });

        var store = new FixturePop3CredentialStore();
        var command = new Pop3AccountCommand(settings, store, new Pop3Connection(store));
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
    public async Task Fetch_Archives_New_And_Previously_Spooled_Mail_In_The_Inbox_Without_Deleting_Or_Duplicating()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-pop3-inbox-");
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var settings = new EmailFetcherOptions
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
                Options.Create(settings),
                new HostingEnvironment { ContentRootPath = directory.FullName },
                new Pop3Connection(new FixturePop3CredentialStore()),
                database,
                NullLogger<EmailFetcher>.Instance);

            var firstPoll = ServeMailboxAsync(listener, timeout.Token, supportsUids: true);
            Assert.That(await fetcher.FetchAsync(settings, spool, timeout.Token), Is.EqualTo(2));
            Assert.That(await firstPoll, Is.EqualTo(new[] { "RETR 2", "QUIT" }));

            var secondPoll = ServeMailboxAsync(listener, timeout.Token, supportsUids: true);
            Assert.That(await fetcher.FetchAsync(settings, spool, timeout.Token), Is.Zero);
            Assert.That(await secondPoll, Is.EqualTo(new[] { "QUIT" }));

            var archive = new ArchiveQueries(database);
            var inbox = archive.ListMessages(new ArchiveListQuery { Flag = ArchiveFlagName.Inbox });
            using (Assert.EnterMultipleScope())
            {
                Assert.That(inbox.Total, Is.EqualTo(2));
                Assert.That(inbox.Messages.Select(message => message.Subject),
                    Is.EquivalentTo(new[] { "fixture", "Recovered from spool" }));
                Assert.That(inbox.Messages.All(message => archive.GetOriginal(message.Id) is { Length: > 0 }), Is.True);
                Assert.That(inbox.Messages.All(message => archive.GetMessage(message.Id)!.Flags.Count == 0), Is.True);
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

    private static async Task<IReadOnlyList<string>> ServeMailboxAsync(
        TcpListener listener,
        CancellationToken cancellationToken,
        bool supportsUids = false)
    {
        using var peer = await listener.AcceptTcpClientAsync(cancellationToken);
        await using var stream = peer.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        await using var writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true)
        {
            AutoFlush = true,
            NewLine = "\r\n"
        };

        await writer.WriteLineAsync("+OK Local POP3 mailbox");
        var transfers = new List<string>();
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            var verb = line.Split(' ', 2)[0];
            var response = verb switch
            {
                "CAPA" => supportsUids ? "+OK\r\nUSER\r\nUIDL\r\n." : "+OK\r\nUSER\r\n.",
                "USER" or "PASS" or "QUIT" => "+OK",
                "STAT" => "+OK 2 64",
                "UIDL" when supportsUids => "+OK\r\n1 fixture-1\r\n2 fixture-2\r\n.",
                "RETR" => "+OK\r\nSubject: fixture\r\n\r\nmessage body\r\n.",
                _ => "-ERR Unexpected command"
            };

            if (verb is "RETR" or "DELE" or "QUIT")
            {
                transfers.Add(line);
            }

            await writer.WriteLineAsync(response);
            if (verb == "QUIT")
            {
                break;
            }
        }

        return transfers;
    }
}
