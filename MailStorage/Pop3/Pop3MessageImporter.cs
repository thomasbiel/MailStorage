using MailKit.Net.Pop3;

namespace MailStorage;

internal sealed class Pop3MessageImporter(Pop3FileArchive files, Pop3ArchiveWriter writer)
{
    private readonly Pop3FileArchive files = files;
    private readonly Pop3ArchiveWriter writer = writer;

    public async Task<bool> ImportAsync(Pop3Client client, int index, string? uid, CancellationToken cancellationToken)
    {
        if (uid is not null && this.writer.ContainsUid(uid)) return false;

        var path = this.files.FindByUid(uid);
        if (path is null)
        {
            this.files.EnsureDirectoryExists();
            await using var message = await client.GetStreamAsync(index, cancellationToken: cancellationToken);
            path = await this.files.SaveMessageAsync(message, uid, cancellationToken);
        }

        var mime = await File.ReadAllBytesAsync(path, cancellationToken);
        return this.writer.SaveMessage(
            mime,
            uid,
            File.GetLastWriteTimeUtc(path),
            cancellationToken);
    }
}
