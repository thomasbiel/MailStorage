using System.Net;
using System.Text;

namespace MailStorage;

internal static class ArchiveMessageHtmlView
{
    internal const string ContentSecurityPolicy =
        "sandbox allow-popups allow-popups-to-escape-sandbox; " +
        "default-src 'none'; script-src 'none'; object-src 'none'; frame-src 'none'; " +
        "connect-src 'none'; form-action 'none'; base-uri 'none'; " +
        "style-src 'unsafe-inline' http: https:; img-src data: http: https:; " +
        "font-src data:; media-src data: http: https:;";

    public static string Render(ArchiveMessageDocument document, CancellationToken cancellationToken)
    {
        var (htmlBody, textBody) = ReadBodies(document.Mime, cancellationToken);
        if (!string.IsNullOrWhiteSpace(htmlBody))
        {
            return IsCompleteDocument(htmlBody)
                ? InjectBaseTarget(htmlBody)
                : BuildDocument(document.Subject, htmlBody);
        }

        var text = !string.IsNullOrWhiteSpace(textBody) ? textBody : document.BodyText;
        var content = $"<pre class=\"plain-text\">{WebUtility.HtmlEncode(text)}</pre>";
        return BuildDocument(document.Subject, content);
    }

    private static (string? Html, string? Text) ReadBodies(byte[]? mime, CancellationToken cancellationToken)
    {
        if (mime is null)
        {
            return (null, null);
        }

        using var stream = new MemoryStream(mime, writable: false);
        using var message = MimeAttachment.ReadMessage(stream, cancellationToken);
        return message is null ? (null, null) : (message.HtmlBody, message.TextBody);
    }

    private static bool IsCompleteDocument(string html)
    {
        var trimmed = html.TrimStart();
        return trimmed.StartsWith("<!doctype", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
    }

    private static string InjectBaseTarget(string html)
    {
        var headStart = html.IndexOf("<head", StringComparison.OrdinalIgnoreCase);
        if (headStart < 0)
        {
            return html;
        }

        var headEnd = html.IndexOf('>', headStart);
        return headEnd < 0 ? html : html.Insert(headEnd + 1, "<base target=\"_blank\">");
    }

    private static string BuildDocument(string subject, string content)
    {
        var builder = new StringBuilder();
        builder.AppendLine("<!DOCTYPE html>");
        builder.AppendLine("<html lang=\"de\">");
        builder.AppendLine("<head>");
        builder.AppendLine("  <meta charset=\"utf-8\">");
        builder.AppendLine("  <meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        builder.AppendLine("  <base target=\"_blank\">");
        builder.Append("  <title>").Append(WebUtility.HtmlEncode(subject)).AppendLine("</title>");
        builder.AppendLine("  <style>");
        builder.AppendLine(
            "    body { margin: 16px; font-family: \"Segoe UI\", system-ui, sans-serif; color: #172620; background: #fff; }");
        builder.AppendLine("    img { max-width: 100%; height: auto; }");
        builder.AppendLine(
            "    pre.plain-text { margin: 0; white-space: pre-wrap; overflow-wrap: anywhere; font: inherit; line-height: 1.6; }");
        builder.AppendLine("  </style>");
        builder.AppendLine("</head>");
        builder.AppendLine("<body>");
        builder.AppendLine(content);
        builder.AppendLine("</body>");
        builder.AppendLine("</html>");
        return builder.ToString();
    }
}
