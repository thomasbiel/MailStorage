using Microsoft.Data.Sqlite;

namespace MailStorage;

internal sealed class ArchiveAttachmentIndexer(ArchiveDatabase database, ILogger<ArchiveAttachmentIndexer> logger)
    : BackgroundService
{
    private const int BatchSize = 64;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private readonly ArchiveDatabase database = database;
    private readonly ILogger<ArchiveAttachmentIndexer> logger = logger;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var indexed = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var batch = this.IndexBatch(stoppingToken);
                if (batch == 0)
                {
                    this.logger.LogInformation("Attachment metadata indexing completed for {MessageCount} messages.", indexed);
                    return;
                }

                indexed += batch;
                await Task.Yield();
            }
            catch (SqliteException exception)
            {
                this.logger.LogWarning(exception, "Attachment metadata indexing will retry.");
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }

    internal int IndexBatch(CancellationToken cancellationToken)
    {
        using var connection = this.database.OpenConnection();
        var ids = ReadPendingIds(connection);
        if (ids.Count == 0) return 0;

        var metadata = new List<(long MessageId, IReadOnlyList<ArchiveAttachment> Attachments)>(ids.Count);
        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            metadata.Add((id, ReadMetadata(connection, id, cancellationToken)));
        }

        using var transaction = connection.BeginTransaction();
        var writer = new AttachmentIndexWriter(connection, transaction);
        foreach (var (messageId, attachments) in metadata)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.Save(messageId, attachments);
        }

        transaction.Commit();
        return ids.Count;
    }

    private static IReadOnlyList<long> ReadPendingIds(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT raw.message_id FROM message_raw AS raw
            WHERE NOT EXISTS (SELECT 1 FROM message_attachment_index AS indexed WHERE indexed.message_id = raw.message_id)
            ORDER BY raw.message_id LIMIT $limit;
            """;

        command.Parameters.AddWithValue("$limit", BatchSize);
        using var rows = command.ExecuteReader();
        var ids = new List<long>();
        while (rows.Read())
        {
            ids.Add(rows.GetInt64(0));
        }

        return ids;
    }

    private static IReadOnlyList<ArchiveAttachment> ReadMetadata(
        SqliteConnection connection,
        long messageId,
        CancellationToken cancellationToken)
    {
        using var stream = new SqliteBlob(connection, "message_raw", "mime", messageId, readOnly: true);
        using var message = MimeAttachment.ReadMessage(stream, cancellationToken);
        return message is null ? [] : MimeAttachment.List(message).Select(attachment => attachment.Info).ToArray();
    }
}
