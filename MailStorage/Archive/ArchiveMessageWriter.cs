using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace MailStorage;

internal sealed class ArchiveMessageWriter(SqliteConnection connection, long accountId)
{
    private readonly SqliteConnection connection = connection;
    private readonly long accountId = accountId;

    public (long Id, bool IsNew, MailMetadata? Metadata) GetOrAdd(
        byte[] mime,
        SqliteTransaction transaction,
        CancellationToken cancellationToken,
        string? receivedAtFallback = null,
        long? folderId = null)
    {
        var fingerprint = SHA256.HashData(mime);
        var existingId = this.FindMessage(fingerprint, transaction);
        if (existingId is { } id) return (id, false, null);

        var metadata = MailMetadata.Read(mime, cancellationToken);
        using var command = this.connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO messages (
                account_id, content_fingerprint, message_id_header, subject, sender, recipients,
                message_date, received_at, archived_at, body_text, folder_id
            )
            VALUES ($account, $hash, $headerId, $subject, $sender, $recipients, $date, $received, $archived, $body, $folder)
            RETURNING id;
            """;

        command.Parameters.AddWithValue("$account", this.accountId);
        command.Parameters.AddWithValue("$hash", fingerprint);
        command.Parameters.AddWithValue("$headerId", (object?)metadata.MessageId ?? DBNull.Value);
        command.Parameters.AddWithValue("$subject", metadata.Subject);
        command.Parameters.AddWithValue("$sender", metadata.Sender);
        command.Parameters.AddWithValue("$recipients", metadata.Recipients);
        command.Parameters.AddWithValue("$date", (object?)metadata.MessageDate ?? DBNull.Value);
        command.Parameters.AddWithValue("$received", (object?)(metadata.ReceivedAt ?? receivedAtFallback) ?? DBNull.Value);
        command.Parameters.AddWithValue("$archived", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$body", metadata.BodyText);
        command.Parameters.AddWithValue("$folder", (object?)folderId ?? DBNull.Value);
        var messageId = (long)command.ExecuteScalar()!;

        this.InsertRawMessage(messageId, mime, transaction);
        new AttachmentIndexWriter(this.connection, transaction).Save(messageId, metadata.Attachments);
        return (messageId, true, metadata);
    }

    private long? FindMessage(byte[] fingerprint, SqliteTransaction transaction)
    {
        using var command = this.connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT id FROM messages WHERE account_id = $account AND content_fingerprint = $hash;";
        command.Parameters.AddWithValue("$account", this.accountId);
        command.Parameters.AddWithValue("$hash", fingerprint);
        return (long?)command.ExecuteScalar();
    }

    private void InsertRawMessage(long messageId, byte[] mime, SqliteTransaction transaction)
    {
        using var command = this.connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO message_raw (account_id, message_id, mime) VALUES ($account, $id, $mime);";
        command.Parameters.AddWithValue("$account", this.accountId);
        command.Parameters.AddWithValue("$id", messageId);
        command.Parameters.AddWithValue("$mime", mime);
        command.ExecuteNonQuery();
    }
}
