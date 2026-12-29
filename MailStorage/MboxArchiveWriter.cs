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
        command.CommandText = """
            INSERT INTO archive_flags (name, sort_position)
            SELECT $flag, COALESCE((SELECT MAX(sort_position) FROM archive_flags), 0) + 1
            WHERE NOT EXISTS (
                SELECT 1 FROM mbox_sources WHERE account_id = $account AND source_path = $path
            )
            ON CONFLICT (name) DO NOTHING;
            INSERT INTO mbox_sources (account_id, source_path, flag_name, flag_id)
            SELECT $account, $path, $flag, id FROM archive_flags WHERE name = $flag
            ON CONFLICT (account_id, source_path) DO NOTHING;
            SELECT id FROM mbox_sources WHERE account_id = $account AND source_path = $path;
            """;

        command.Parameters.AddWithValue("$account", this.accountId);
        command.Parameters.AddWithValue("$path", sourcePath);
        command.Parameters.AddWithValue("$flag", Path.GetFileNameWithoutExtension(sourcePath));
        var sourceId = (long)command.ExecuteScalar()!;
        transaction.Commit();
        return sourceId;
    }

    public bool SaveMessage(long sourceId, byte[] mime, CancellationToken cancellationToken)
    {
        using var transaction = this.connection.BeginTransaction();
        var (messageId, isNew, _) = this.messages.GetOrAdd(mime, transaction, cancellationToken);
        this.LinkSource(messageId, sourceId, transaction);
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return isNew;
    }

    private void LinkSource(long messageId, long sourceId, SqliteTransaction transaction)
    {
        using var command = this.connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO message_mbox_sources (account_id, message_id, mbox_source_id)
            VALUES ($account, $message, $source)
            ON CONFLICT (account_id, message_id, mbox_source_id) DO NOTHING;
            """;

        command.Parameters.AddWithValue("$account", this.accountId);
        command.Parameters.AddWithValue("$message", messageId);
        command.Parameters.AddWithValue("$source", sourceId);
        command.ExecuteNonQuery();
    }
}
