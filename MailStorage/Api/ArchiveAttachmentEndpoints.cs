using System.IO.Compression;
using Microsoft.Net.Http.Headers;

namespace MailStorage;

internal static class ArchiveAttachmentEndpoints
{
    private const string DownloadContentType = "application/octet-stream";

    public static void MapArchiveAttachments(this RouteGroupBuilder api)
    {
        api.MapGet("/messages/{id:long}/attachments/{attachmentId:int}", DownloadAttachment);
        api.MapGet("/messages/{id:long}/attachments.zip", DownloadAll);
    }

    private static IResult DownloadAttachment(
        long id,
        int attachmentId,
        bool? download,
        ArchiveQueries archive,
        HttpContext context)
    {
        if (attachmentId <= 0) return Results.NotFound();

        var attachments = ReadAttachments(id, archive, context);
        if (attachmentId > attachments.Count) return Results.NotFound();

        var attachment = attachments[attachmentId - 1];
        var previewType = download is true ? null : attachment.PreviewContentType;
        context.Response.Headers.XContentTypeOptions = "nosniff";
        if (previewType is not null)
        {
            var disposition = new ContentDispositionHeaderValue("inline");
            disposition.SetHttpFileName(attachment.Info.Name);
            context.Response.Headers.ContentDisposition = disposition.ToString();
        }

        return Results.Stream(
            stream => attachment.WriteAsync(stream, context.RequestAborted),
            previewType ?? DownloadContentType,
            previewType is null ? attachment.Info.Name : null);
    }

    private static IResult DownloadAll(long id, ArchiveQueries archive, HttpContext context)
    {
        var attachments = ReadAttachments(id, archive, context);
        return attachments.Count == 0
            ? Results.NotFound()
            : Results.Stream(
                stream => WriteZipAsync(stream, attachments, context.RequestAborted),
                "application/zip",
                $"Anhänge-{id}.zip");
    }

    private static IReadOnlyList<MimeAttachment> ReadAttachments(long id, ArchiveQueries archive, HttpContext context)
    {
        var mime = archive.GetOriginal(id);
        if (mime is null) return [];

        var stream = new MemoryStream(mime, writable: false);
        context.Response.RegisterForDispose(stream);
        var message = MimeAttachment.ReadMessage(stream, context.RequestAborted);
        if (message is null) return [];

        context.Response.RegisterForDispose(message);
        return MimeAttachment.List(message);
    }

    internal static async Task WriteZipAsync(
        Stream destination,
        IReadOnlyList<MimeAttachment> attachments,
        CancellationToken cancellationToken)
    {
        // ZIP writes entry metadata synchronously on non-seekable streams. Stage the archive before sending it.
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
        };

        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        await using var file = new FileStream(path, options);
        await CreateZipAsync(file, attachments, cancellationToken);
        file.Position = 0;
        await file.CopyToAsync(destination, cancellationToken);
    }

    private static async Task CreateZipAsync(
        Stream destination,
        IReadOnlyList<MimeAttachment> attachments,
        CancellationToken cancellationToken)
    {
        await using var zip = await ZipArchive.CreateAsync(
            destination,
            ZipArchiveMode.Create,
            leaveOpen: true,
            entryNameEncoding: null,
            cancellationToken);

        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var attachment in attachments)
        {
            var name = AttachmentFileName.MakeUnique(attachment.Info.Name, usedNames);
            var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
            await using var file = await entry.OpenAsync(cancellationToken);
            await attachment.WriteAsync(file, cancellationToken);
        }
    }
}
