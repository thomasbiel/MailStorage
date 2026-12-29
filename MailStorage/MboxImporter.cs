namespace MailStorage;

public sealed class MboxImporter(ArchiveDatabase database)
{
    private readonly ArchiveDatabase database = database ?? throw new ArgumentNullException(nameof(database));

    public int Import(long accountId, string mboxPath, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(mboxPath);
        cancellationToken.ThrowIfCancellationRequested();

        var sourcePath = Path.GetFullPath(mboxPath);
        using var source = File.OpenRead(sourcePath);
        using var connection = this.database.OpenConnection();
        var archive = new MboxArchiveWriter(connection, accountId);
        var sourceId = archive.RegisterSource(sourcePath);
        var imported = 0;
        foreach (var mime in MboxReader.ReadMessages(source, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (archive.SaveMessage(sourceId, mime, cancellationToken))
            {
                imported++;
            }
        }

        return imported;
    }
}
