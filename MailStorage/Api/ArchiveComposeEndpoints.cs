using System.Net;
using System.Text;
using MailKit;
using MailKit.Net.Smtp;
using MimeKit;
using MimeKit.Utils;

namespace MailStorage;

internal static class ArchiveComposeEndpoints
{
    internal const int MaxAttachments = 20;
    internal const int MaxAttachmentBytes = 10 * 1024 * 1024;
    internal const int MaxTotalAttachmentBytes = 20 * 1024 * 1024;
    private const string New = "new";
    private const string Reply = "reply";
    private const string Forward = "forward";

    public static void MapArchiveCompose(this RouteGroupBuilder api)
    {
        api.MapGet("/compose/new", GetNewDraft);
        api.MapPost("/compose/new", SendNewAsync);
        api.MapGet("/messages/{id:long}/compose/{mode}", GetDraft);
        api.MapPost("/messages/{id:long}/compose/{mode}", SendAsync);
    }

    private static IResult GetNewDraft(EmailSender sender)
    {
        return Results.Ok(CreateNewDraft(sender.IsConfigured));
    }

    internal static ArchiveComposeDraft CreateNewDraft(bool canSend)
    {
        return new ArchiveComposeDraft(
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            [],
            canSend);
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
                string.Empty,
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
            string.Empty,
            string.Empty,
            WithSubjectPrefix(subject, "Re:", "AW:"),
            $"\n\n{sender} schrieb:\n{quote}",
            [],
            canSend);
    }

    private static Task<IResult> SendNewAsync(
        ArchiveComposeInput input,
        EmailSender sender,
        SentMessageArchive sentArchive,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        return SendMessageAsync(null, New, input, null, sender, sentArchive, context, cancellationToken);
    }

    private static Task<IResult> SendAsync(
        long id,
        string mode,
        ArchiveComposeInput input,
        ArchiveQueries archive,
        EmailSender sender,
        SentMessageArchive sentArchive,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (mode is not (Reply or Forward)) return Task.FromResult<IResult>(Results.NotFound());

        return SendMessageAsync(id, mode, input, archive, sender, sentArchive, context, cancellationToken);
    }

    private static async Task<IResult> SendMessageAsync(
        long? id,
        string mode,
        ArchiveComposeInput input,
        ArchiveQueries? archive,
        EmailSender sender,
        SentMessageArchive sentArchive,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var host = context.Request.Host.Host.Trim('[', ']');
        if (!string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) &&
            (!IPAddress.TryParse(host, out var address) || !IPAddress.IsLoopback(address)))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!TryParseAddresses(input.To, required: true, out var to))
        {
            return Results.Problem("Bitte eine gültige Empfängeradresse angeben.", statusCode: 400);
        }

        if (!TryParseAddresses(input.Cc, required: false, out var cc))
        {
            return Results.Problem("Bitte gültige Cc-Adressen angeben.", statusCode: 400);
        }

        if (!TryParseAddresses(input.Bcc, required: false, out var bcc))
        {
            return Results.Problem("Bitte gültige Bcc-Adressen angeben.", statusCode: 400);
        }

        if (input.Subject?.Any(char.IsControl) == true)
        {
            return Results.Problem("Der Betreff enthält ungültige Zeichen.", statusCode: 400);
        }

        if (!sender.IsConfigured)
        {
            return Results.Problem("Der Mailversand ist noch nicht eingerichtet.", statusCode: 503);
        }

        if (id is not null && archive!.GetMessage(id.Value) is null) return Results.NotFound();

        if (!TryCreateUploadedAttachments(input.Attachments, out var uploaded, out var attachmentError))
        {
            return Results.Problem(attachmentError, statusCode: 400);
        }

        using var outgoing = new MimeMessage
        {
            Subject = input.Subject ?? string.Empty,
            Date = DateTimeOffset.UtcNow,
            MessageId = MimeUtils.GenerateMessageId()
        };
        outgoing.To.AddRange(to);
        if (cc.Count > 0) outgoing.Cc.AddRange(cc);
        if (bcc.Count > 0) outgoing.Bcc.AddRange(bcc);
        var text = new TextPart("plain") { Text = input.Body ?? string.Empty };
        var bytes = id is not null && mode == Forward ? archive!.GetOriginal(id.Value) : null;
        using var stream = bytes is null ? null : new MemoryStream(bytes, writable: false);
        using var original = stream is null ? null : MimeAttachment.ReadMessage(stream, cancellationToken);
        var attachments = original is null ? [] : MimeAttachment.List(original);
        var mixed = attachments.Count == 0 && uploaded.Count == 0 ? null : new Multipart("mixed") { text };
        outgoing.Body = mixed is null ? text : mixed;

        if (mode == Reply && id is not null)
        {
            AddReplyHeaders(outgoing, archive!.GetOriginalHeaders(id.Value, cancellationToken));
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

                foreach (var part in uploaded)
                {
                    mixed.Add(part);
                }
            }

            await sender.SendAsync(outgoing, cancellationToken);
            using var sent = new MemoryStream();
            outgoing.WriteTo(FormatOptions.Default, sent, cancellationToken);
            sentArchive.Save(sent.ToArray(), cancellationToken);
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

    private static bool TryParseAddresses(string? value, bool required, out InternetAddressList addresses)
    {
        addresses = [];
        if (string.IsNullOrWhiteSpace(value)) return !required;
        if (value.Any(char.IsControl) || !InternetAddressList.TryParse(value, out var parsed) ||
            parsed is null || !parsed.Mailboxes.Any())
        {
            return false;
        }

        addresses = parsed;
        return true;
    }

    internal static bool TryCreateUploadedAttachments(
        IReadOnlyList<ComposeAttachmentInput>? inputs,
        out IReadOnlyList<MimePart> parts,
        out string error)
    {
        var uploaded = new List<MimePart>();
        parts = uploaded;
        error = string.Empty;
        if (inputs is null) return true;

        if (inputs.Count > MaxAttachments)
        {
            error = $"Eine Mail kann höchstens {MaxAttachments} Anhänge enthalten.";
            return false;
        }

        long totalBytes = 0;
        foreach (var input in inputs)
        {
            var name = input?.Name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 255 || name.Any(char.IsControl) ||
                name.IndexOfAny(['/', '\\']) >= 0 || name is "." or "..")
            {
                error = "Der Name eines Anhangs ist ungültig.";
                DisposeUploaded(uploaded);
                return false;
            }

            byte[] bytes;
            try
            {
                bytes = string.IsNullOrEmpty(input!.ContentBase64)
                    ? []
                    : Convert.FromBase64String(input.ContentBase64);
            }
            catch (FormatException)
            {
                error = $"Der Anhang „{name}“ enthält ungültige Daten.";
                DisposeUploaded(uploaded);
                return false;
            }

            if (bytes.Length > MaxAttachmentBytes)
            {
                error = $"Der Anhang „{name}“ ist zu groß.";
                DisposeUploaded(uploaded);
                return false;
            }

            totalBytes += bytes.Length;
            if (totalBytes > MaxTotalAttachmentBytes)
            {
                error = "Die Anhänge sind zusammen zu groß.";
                DisposeUploaded(uploaded);
                return false;
            }

            uploaded.Add(new MimePart("application", "octet-stream")
            {
                FileName = name,
                Content = new MimeContent(new MemoryStream(bytes, writable: false)),
                ContentTransferEncoding = ContentEncoding.Base64
            });
        }

        return true;
    }

    private static void DisposeUploaded(IEnumerable<MimePart> parts)
    {
        foreach (var part in parts)
        {
            part.Dispose();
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
