using System.Net;
using System.Net.Sockets;
using System.Text;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using NUnit.Framework;

namespace MailStorage.Tests;

public sealed class EmailSenderTests
{
    [Test]
    public async Task Sends_Composed_Mail_Through_A_Local_Smtp_Server()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var fixture = ReceiveAsync(listener, timeout.Token);
        var sender = new EmailSender(
            new Pop3ConnectionSettings { Host = "pop.example.test", UserName = "account@example.test" },
            Options.Create(new EmailSenderOptions
            {
                Host = "127.0.0.1",
                Port = ((IPEndPoint)listener.LocalEndpoint).Port,
                SocketOptions = SecureSocketOptions.None
            }),
            new FixturePop3CredentialStore());

        using var message = new MimeMessage { Subject = "Fwd: Beispiel" };
        message.To.Add(MailboxAddress.Parse("recipient@example.test"));
        message.Body = new Multipart("mixed")
        {
            new TextPart("plain") { Text = "Weitergeleitete Nachricht" },
            new MimePart("application", "zip")
            {
                FileName = "Archiv.zip",
                Content = new MimeContent(new MemoryStream([0x50, 0x4b, 3, 4], writable: false)),
                ContentTransferEncoding = ContentEncoding.Base64
            }
        };
        await sender.SendAsync(message, timeout.Token);

        using var received = await fixture;
        using var payload = new MemoryStream();
        var attachment = (MimePart)received.Attachments.Single();
        await attachment.Content!.DecodeToAsync(payload, timeout.Token);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(received.From.Mailboxes.Single().Address, Is.EqualTo("account@example.test"));
            Assert.That(received.To.Mailboxes.Single().Address, Is.EqualTo("recipient@example.test"));
            Assert.That(received.Subject, Is.EqualTo("Fwd: Beispiel"));
            Assert.That(received.TextBody, Does.Contain("Weitergeleitete Nachricht"));
            Assert.That(attachment.FileName, Is.EqualTo("Archiv.zip"));
            Assert.That(payload.ToArray(), Is.EqualTo(new byte[] { 0x50, 0x4b, 3, 4 }));
        }
    }

    [Test]
    public void Draft_Uses_Reply_To_And_Forward_Does_Not_Copy_Bcc()
    {
        var detail = new ArchiveMessageDetail(
            new ArchiveMessage(
                1,
                "Beispiel",
                "Absender <sender@example.test>",
                null,
                true,
                null,
                HasAttachments: true),
            "hidden@example.test",
            "Originaltext",
            ArchiveFolderName.Inbox,
            1,
            FolderType.Inbox,
            [new ArchiveAttachment(1, "Archiv.zip")],
            false);

        var headers = new HeaderList
        {
            { HeaderId.ReplyTo, "answer@example.test" },
            { HeaderId.To, "visible@example.test" },
            { HeaderId.Bcc, "hidden@example.test" }
        };
        var reply = ArchiveComposeEndpoints.CreateDraft(detail, headers, forward: false, canSend: true);
        var forward = ArchiveComposeEndpoints.CreateDraft(detail, headers, forward: true, canSend: true);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(reply.To, Is.EqualTo("answer@example.test"));
            Assert.That(reply.Cc, Is.Empty);
            Assert.That(reply.Bcc, Is.Empty);
            Assert.That(reply.Subject, Is.EqualTo("Re: Beispiel"));
            Assert.That(reply.Body, Does.Contain("> Originaltext"));
            Assert.That(reply.Attachments, Is.Empty);
            Assert.That(forward.To, Is.Empty);
            Assert.That(forward.Cc, Is.Empty);
            Assert.That(forward.Bcc, Is.Empty);
            Assert.That(forward.Body, Does.Contain("visible@example.test").And.Not.Contain("hidden@example.test"));
            Assert.That(forward.Attachments.Single().Name, Is.EqualTo("Archiv.zip"));
        }
    }

    [Test]
    public async Task Sends_Through_Smtp_Account_Stored_In_Database()
    {
        var directory = Directory.CreateTempSubdirectory("mailstorage-smtp-account-");
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var fixture = ReceiveAsync(listener, timeout.Token);
            var database = new ArchiveDatabase(Path.Combine(directory.FullName, "archive.sqlite"));
            var accounts = new ArchiveAccountStore(database);
            var (_, account) = accounts.Create(new ArchiveAccountInput(
                "Privat",
                "pop3",
                "pop.example.test",
                995,
                "SslOnConnect",
                "account@example.test",
                "127.0.0.1",
                ((IPEndPoint)listener.LocalEndpoint).Port,
                "None"));
            var sender = new EmailSender(accounts, new FixturePop3CredentialStore());

            using var message = new MimeMessage { Subject = "Kontotest" };
            message.To.Add(MailboxAddress.Parse("recipient@example.test"));
            message.Body = new TextPart("plain") { Text = "Hallo" };
            await sender.SendAsync(message, timeout.Token);

            using var received = await fixture;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(account, Is.Not.Null);
                Assert.That(sender.IsConfigured, Is.True);
                Assert.That(received.From.Mailboxes.Single().Address, Is.EqualTo("account@example.test"));
                Assert.That(received.To.Mailboxes.Single().Address, Is.EqualTo("recipient@example.test"));
                Assert.That(received.Subject, Is.EqualTo("Kontotest"));
            }
        }
        finally
        {
            foreach (var file in directory.EnumerateFiles())
            {
                file.Delete();
            }

            directory.Delete();
        }
    }

    [Test]
    public void Prepares_New_Draft_And_Validates_Uploaded_Attachments()
    {
        var draft = ArchiveComposeEndpoints.CreateNewDraft(canSend: true);
        var valid = ArchiveComposeEndpoints.TryCreateUploadedAttachments(
            [new ComposeAttachmentInput("Notiz.txt", Convert.ToBase64String([1, 2, 3]))],
            out var parts,
            out var error);
        var invalidName = ArchiveComposeEndpoints.TryCreateUploadedAttachments(
            [new ComposeAttachmentInput("../Notiz.txt", Convert.ToBase64String([1]))],
            out _,
            out var nameError);
        var invalidData = ArchiveComposeEndpoints.TryCreateUploadedAttachments(
            [new ComposeAttachmentInput("Notiz.txt", "kein-base64!")],
            out _,
            out var dataError);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.To, Is.Empty);
            Assert.That(draft.Cc, Is.Empty);
            Assert.That(draft.Bcc, Is.Empty);
            Assert.That(draft.Subject, Is.Empty);
            Assert.That(draft.Body, Is.Empty);
            Assert.That(draft.Attachments, Is.Empty);
            Assert.That(draft.CanSend, Is.True);
            Assert.That(valid, Is.True);
            Assert.That(error, Is.Empty);
            Assert.That(parts.Single().FileName, Is.EqualTo("Notiz.txt"));
            Assert.That(invalidName, Is.False);
            Assert.That(nameError, Is.Not.Empty);
            Assert.That(invalidData, Is.False);
            Assert.That(dataError, Is.Not.Empty);
        }

        foreach (var part in parts)
        {
            part.Dispose();
        }
    }

    private static async Task<MimeMessage> ReceiveAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        using var peer = await listener.AcceptTcpClientAsync(cancellationToken);
        await using var stream = peer.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        await using var writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true)
        {
            AutoFlush = true,
            NewLine = "\r\n"
        };

        await writer.WriteLineAsync("220 localhost SMTP");
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            var verb = line.Split(' ', 2)[0];
            if (verb == "DATA")
            {
                await writer.WriteLineAsync("354 End with a dot");
                var body = new StringBuilder();
                while (await reader.ReadLineAsync(cancellationToken) is { } part && part != ".")
                {
                    body.Append(part.StartsWith("..", StringComparison.Ordinal) ? part[1..] : part).Append("\r\n");
                }

                await writer.WriteLineAsync("250 Accepted");
                using var mime = new MemoryStream(Encoding.ASCII.GetBytes(body.ToString()));
                return MimeMessage.Load(mime, cancellationToken);
            }

            var response = verb switch
            {
                "EHLO" => "250-localhost\r\n250 AUTH PLAIN",
                "AUTH" => "235 Authenticated",
                "MAIL" or "RCPT" => "250 OK",
                _ => "500 Unsupported command"
            };
            await writer.WriteLineAsync(response);
        }

        throw new IOException("The SMTP connection closed before DATA.");
    }
}
