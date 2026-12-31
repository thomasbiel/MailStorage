using MimeKit;

namespace MailStorage;

internal sealed class MimeAttachment(ArchiveAttachment info, MimeEntity part)
{
    private readonly MimeEntity part = part;

    public ArchiveAttachment Info { get; } = info;
    public MimeEntity Part => this.part;

    public string? PreviewContentType
    {
        get
        {
            var contentType = this.part.ContentType.MimeType.ToLowerInvariant();
            if (contentType is "application/octet-stream" or "application/unknown")
            {
                contentType = MimeTypes.GetMimeType(this.Info.Name);
            }

            return contentType switch
            {
                "text/plain" => GetPlainTextContentType(this.part.ContentType.Charset),
                "application/pdf" or "image/png" or "image/jpeg" or "image/gif" or "image/webp" or "image/avif"
                    or "audio/mpeg" or "audio/ogg" or "audio/wav" or "video/mp4" or "video/webm" => contentType,
                _ => null
            };
        }
    }

    public Task WriteAsync(Stream destination, CancellationToken cancellationToken)
    {
        return this.part switch
        {
            MimePart file => file.Content?.DecodeToAsync(destination, cancellationToken) ?? Task.CompletedTask,
            MessagePart message => message.Message?.WriteToAsync(destination, cancellationToken) ?? Task.CompletedTask,
            _ => this.part.WriteToAsync(destination, cancellationToken)
        };
    }

    public static MimeMessage? ReadMessage(Stream stream, CancellationToken cancellationToken)
    {
        try
        {
            return MimeMessage.Load(stream, MimeContentStorage.Source, cancellationToken);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static IReadOnlyList<MimeAttachment> List(MimeMessage message)
    {
        var attachments = new List<MimeAttachment>();
        Collect(message.Body, attachments);
        return attachments;
    }

    private static void Collect(MimeEntity? entity, List<MimeAttachment> attachments)
    {
        if (entity is null) return;

        var name = entity.ContentDisposition?.FileName ?? entity.ContentType.Name;
        if (entity.IsAttachment || (entity is not Multipart && (!string.IsNullOrWhiteSpace(name) || entity is MessagePart)))
        {
            var id = attachments.Count + 1;
            var fileName = AttachmentFileName.Create(name, id, entity.ContentType.MimeType);
            attachments.Add(new MimeAttachment(new ArchiveAttachment(id, fileName), entity));
        }
        else if (entity is Multipart multipart)
        {
            foreach (var child in multipart)
            {
                Collect(child, attachments);
            }
        }
    }

    private static string GetPlainTextContentType(string? charset)
    {
        return !string.IsNullOrEmpty(charset) && charset.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.')
            ? $"text/plain; charset={charset}"
            : "text/plain; charset=utf-8";
    }
}
