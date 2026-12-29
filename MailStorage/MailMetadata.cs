using System.Globalization;
using MimeKit;
using MimeKit.Text;
using MimeKit.Utils;

namespace MailStorage;

internal sealed record MailMetadata(
    string? MessageId,
    string Subject,
    string Sender,
    string Recipients,
    string? MessageDate,
    string? ReceivedAt,
    string BodyText,
    IReadOnlyList<ArchiveAttachment> Attachments,
    IReadOnlyList<string> SenderAddresses,
    IReadOnlyList<string> RecipientAddresses)
{
    private static readonly MailMetadata Empty = new(
        null,
        string.Empty,
        string.Empty,
        string.Empty,
        null,
        null,
        string.Empty,
        [],
        [],
        []);

    public static MailMetadata Read(byte[] mime, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(mime, writable: false);
        using var message = MimeAttachment.ReadMessage(stream, cancellationToken);
        if (message is null) return Empty;

        var recipients = string.Join(", ", message.To.Concat(message.Cc).Concat(message.Bcc));
        var senderAddresses = message.From.Mailboxes.Select(mailbox => mailbox.Address).ToArray();
        var recipientAddresses = message.To.Mailboxes
            .Concat(message.Cc.Mailboxes)
            .Concat(message.Bcc.Mailboxes)
            .Select(mailbox => mailbox.Address)
            .ToArray();
        var date = message.Date == DateTimeOffset.MinValue
            ? null
            : message.Date.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

        return new MailMetadata(
            message.MessageId,
            message.Subject ?? string.Empty,
            message.From.ToString(),
            recipients,
            date,
            ReadReceivedAt(message.Headers),
            message.TextBody ?? ConvertHtml(message.HtmlBody),
            MimeAttachment.List(message).Select(attachment => attachment.Info).ToArray(),
            senderAddresses,
            recipientAddresses);
    }

    private static string ConvertHtml(string? html)
    {
        return html is null ? string.Empty : new HtmlToText().Convert(html);
    }

    private static string? ReadReceivedAt(HeaderList headers)
    {
        foreach (var header in headers)
        {
            if (header.Id != HeaderId.Received)
            {
                continue;
            }

            var value = header.Value;
            var separator = value.LastIndexOf(';');
            if (separator >= 0 && DateUtils.TryParse(value[(separator + 1)..], out var date))
            {
                return date.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            }
        }

        return null;
    }
}
