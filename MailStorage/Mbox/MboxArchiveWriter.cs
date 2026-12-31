using Microsoft.Data.Sqlite;

namespace MailStorage;

internal sealed class MboxArchiveWriter(SqliteConnection connection, long accountId)
{
    private readonly SqliteConnection connection = connection;
    private readonly long accountId = accountId;
    private readonly ArchiveMessageWriter messages = new(connection, accountId);

    public long RegisterSource(string sourcePath)
    {
        using var transaction = this.connection.BeginTransaction();
        using var command = this.connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT id FROM mbox_sources WHERE account_id = $account AND source_path = $path;";
        command.Parameters.AddWithValue("$account", this.accountId);
        command.Parameters.AddWithValue("$path", sourcePath);
        if (command.ExecuteScalar() is long existingId) return existingId;

        var sourceName = Path.GetFileNameWithoutExtension(sourcePath);
        var folderId = this.ResolveImportFolder(sourceName, transaction);
        command.CommandText = """
            INSERT INTO mbox_sources (account_id, source_path, folder_name, folder_id)
            VALUES ($account, $path, $sourceName, $folderId)
            RETURNING id;
            """;

        command.Parameters.AddWithValue("$sourceName", sourceName);
        command.Parameters.AddWithValue("$folderId", folderId);
        var sourceId = (long)command.ExecuteScalar()!;
        transaction.Commit();
        return sourceId;
    }

    private long ResolveImportFolder(string sourceName, SqliteTransaction transaction)
    {
        var folderType = sourceName.ToLowerInvariant() switch
        {
            "inbox" => FolderType.Inbox,
            "sent" or "gesendet" => FolderType.Sent,
            _ => FolderType.Custom
        };

        using var command = this.connection.CreateCommand();
        command.Transaction = transaction;
        if (folderType != FolderType.Custom)
        {
            command.CommandText = "SELECT id FROM archive_folders WHERE folder_type = $folderType;";
            command.Parameters.AddWithValue("$folderType", (int)folderType);
            return (long)command.ExecuteScalar()!;
        }

        command.CommandText = """
            WITH RECURSIVE names (suffix, candidate) AS (
                VALUES (0, $name)
                UNION ALL
                SELECT suffix + 1, $name || CASE suffix WHEN 0 THEN ' (Import)' ELSE ' (Import ' || (suffix + 1) || ')' END
                FROM names
                WHERE EXISTS (SELECT 1 FROM archive_folders WHERE name = candidate AND folder_type <> $custom)
            )
            INSERT INTO archive_folders (name, sort_position)
            SELECT candidate, (SELECT COALESCE(MAX(sort_position), 0) + 1 FROM archive_folders) FROM names
            WHERE NOT EXISTS (SELECT 1 FROM archive_folders WHERE name = candidate AND folder_type <> $custom)
            ON CONFLICT (name) DO UPDATE SET name = archive_folders.name
            RETURNING id;
            """;

        command.Parameters.AddWithValue("$name", sourceName);
        command.Parameters.AddWithValue("$custom", (int)FolderType.Custom);
        return (long)command.ExecuteScalar()!;
    }

    public bool SaveMessage(long sourceId, byte[] mime, CancellationToken cancellationToken)
    {
        using var transaction = this.connection.BeginTransaction();
        var (messageId, isNew, _) = this.messages.GetOrAdd(mime, transaction, cancellationToken);
        this.LinkSource(
            messageId,
            sourceId,
            isNew,
            transaction);
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return isNew;
    }

    private void LinkSource(long messageId, long sourceId, bool isNew, SqliteTransaction transaction)
    {
        using var command = this.connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO message_mbox_sources (account_id, message_id, mbox_source_id)
            VALUES ($account, $message, $source)
            ON CONFLICT (account_id, message_id, mbox_source_id) DO NOTHING;
            UPDATE messages
            SET folder_id = COALESCE((SELECT folder_id FROM mbox_sources WHERE id = $source), folder_id)
            WHERE id = $message AND $isNew = 1;
            """;

        command.Parameters.AddWithValue("$account", this.accountId);
        command.Parameters.AddWithValue("$message", messageId);
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$isNew", isNew);
        command.ExecuteNonQuery();
    }
}
