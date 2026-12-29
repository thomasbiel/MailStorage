using System.Net;
using System.Text;
using MailKit;
using MailKit.Net.Smtp;
using MimeKit;
using MimeKit.Utils;

namespace MailStorage;

internal static class ArchiveComposeEndpoints
{
    private const string Reply = "reply";
    private const string Forward = "forward";

    public static void MapArchiveCompose(this RouteGroupBuilder api)
    {
        api.MapGet("/messages/{id:long}/compose/{mode}", GetDraft);
        api.MapPost("/messages/{id:long}/compose/{mode}", SendAsync);
    }

    private static IResult GetDraft(
        long id,
        string mode,
        ArchiveQueries archive,
        EmailSender sender,
        CancellationToken cancellationToken)
    {
        if (mode is not (Reply or Forward)) return Results.NotFound();

        var detail = archive.GetMessage(id);
        if (detail is null) return Results.NotFound();

        var headers = archive.GetOriginalHeaders(id, cancellationToken);
        return Results.Ok(CreateDraft(detail, headers, mode == Forward, sender.IsConfigured));
    }

    internal static ArchiveComposeDraft CreateDraft(
        ArchiveMessageDetail detail,
        HeaderList? headers,
        bool forward,
        bool canSend)
    {
        var subject = detail.Message.Subject;
        var sender = detail.Message.Sender;
        if (forward)
        {
            var body = new StringBuilder();
            body.AppendLine().AppendLine().AppendLine("---------- Weitergeleitete Nachricht ----------");
            body.AppendLine($"Von: {sender}");
            if (headers?[HeaderId.Date] is { Length: > 0 } date) body.AppendLine($"Datum: {date}");

            body.AppendLine($"Betreff: {subject}");
            if (headers?[HeaderId.To] is { Length: > 0 } to) body.AppendLine($"An: {to}");

            if (headers?[HeaderId.Cc] is { Length: > 0 } cc) body.AppendLine($"Cc: {cc}");

            body.AppendLine().Append(detail.Body);
            return new ArchiveComposeDraft(
                string.Empty,
                WithSubjectPrefix(subject, "Fwd:", "Fw:", "WG:"),
                body.ToString(),
                detail.Attachments,
                canSend);
        }

        var address = headers?[HeaderId.ReplyTo] is { Length: > 0 } replyTo
            && InternetAddressList.TryParse(replyTo, out var replies)
            ? replies.ToString()
            : sender;

        var quote = string.Join('\n', detail.Body.ReplaceLineEndings("\n").Split('\n').Select(line =>
            line.Length == 0 ? ">" : $"> {line}"));

        return new ArchiveComposeDraft(
            address,
            WithSubjectPrefix(subject, "Re:", "AW:"),
            $"\n\n{sender} schrieb:\n{quote}",
            [],
            canSend);
    }

    private static async Task<IResult> SendAsync(
        long id,
        string mode,
        ArchiveComposeInput input,
        ArchiveQueries archive,
        EmailSender sender,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (mode is not (Reply or Forward)) return Results.NotFound();

        var host = context.Request.Host.Host.Trim('[', ']');
        if (!string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) &&
            (!IPAddress.TryParse(host, out var address) || !IPAddress.IsLoopback(address)))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (string.IsNullOrWhiteSpace(input.To) || input.To.Any(char.IsControl) ||
            !InternetAddressList.TryParse(input.To, out var recipients) || !recipients.Mailboxes.Any())
        {
            return Results.Problem("Bitte eine gültige Empfängeradresse angeben.", statusCode: 400);
        }

        if (input.Subject?.Any(char.IsControl) == true)
        {
            return Results.Problem("Der Betreff enthält ungültige Zeichen.", statusCode: 400);
        }

        if (!sender.IsConfigured)
        {
            return Results.Problem("Der Mailversand ist noch nicht eingerichtet.", statusCode: 503);
        }

        if (archive.GetMessage(id) is null) return Results.NotFound();

        using var outgoing = new MimeMessage { Subject = input.Subject ?? string.Empty };
        outgoing.To.AddRange(recipients);
        var text = new TextPart("plain") { Text = input.Body ?? string.Empty };
        var bytes = mode == Forward ? archive.GetOriginal(id) : null;
        using var stream = bytes is null ? null : new MemoryStream(bytes, writable: false);
        using var original = stream is null ? null : MimeAttachment.ReadMessage(stream, cancellationToken);
        var attachments = original is null ? [] : MimeAttachment.List(original);
        var mixed = attachments.Count == 0 ? null : new Multipart("mixed") { text };
        outgoing.Body = mixed is null ? text : mixed;

        if (mode == Reply)
        {
            AddReplyHeaders(outgoing, archive.GetOriginalHeaders(id, cancellationToken));
        }

        try
        {
            if (mixed is not null)
            {
                foreach (var attachment in attachments)
                {
                    if (!attachment.Part.IsAttachment)
                    {
                        attachment.Part.ContentDisposition = new ContentDisposition(ContentDisposition.Attachment)
                        {
                            FileName = attachment.Info.Name
                        };
                    }

                    mixed.Add(attachment.Part);
                }
            }

            await sender.SendAsync(outgoing, cancellationToken);
            return Results.NoContent();
        }
        catch (InvalidOperationException exception)
        {
            return Results.Problem(exception.Message, statusCode: 503);
        }
        catch (Exception exception) when (exception is IOException or SmtpCommandException or
            MailKit.Security.AuthenticationException or MailKit.Security.SslHandshakeException or
            System.Net.Sockets.SocketException or ServiceNotConnectedException)
        {
            return Results.Problem("Der Versand über SMTP konnte nicht bestätigt werden. Prüfe den Postausgang.", statusCode: 502);
        }
        finally
        {
            if (mixed is not null)
            {
                foreach (var attachment in attachments)
                {
                    mixed.Remove(attachment.Part);
                }
            }
        }
    }

    private static void AddReplyHeaders(MimeMessage outgoing, HeaderList? headers)
    {
        if (headers is null) return;

        foreach (var reference in MimeUtils.EnumerateReferences(headers[HeaderId.References] ?? string.Empty))
        {
            outgoing.References.Add(reference);
        }

        var messageId = MimeUtils.ParseMessageId(headers[HeaderId.MessageId] ?? string.Empty);
        if (messageId is null) return;

        outgoing.InReplyTo = messageId;
        if (!outgoing.References.Contains(messageId)) outgoing.References.Add(messageId);
    }

    private static string WithSubjectPrefix(string subject, string prefix, params string[] alternatives)
    {
        return subject.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || alternatives.Any(candidate => subject.StartsWith(candidate, StringComparison.OrdinalIgnoreCase))
            ? subject
            : $"{prefix} {subject}".TrimEnd();
    }
}
