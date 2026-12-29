using Microsoft.Data.Sqlite;

namespace MailStorage;

internal sealed class AttachmentIndexWriter(SqliteConnection connection, SqliteTransaction transaction)
{
    private readonly SqliteConnection connection = connection;
    private readonly SqliteTransaction transaction = transaction;

    public void Save(long messageId, IReadOnlyList<ArchiveAttachment> attachments)
    {
        using var command = this.connection.CreateCommand();
        command.Transaction = this.transaction;
        command.Parameters.AddWithValue("$message", messageId);
        command.CommandText = "INSERT INTO message_attachment_index (message_id) VALUES ($message) ON CONFLICT DO NOTHING;";
        command.ExecuteNonQuery();
        command.CommandText = """
            INSERT INTO message_attachments (message_id, attachment_id, file_name)
            VALUES ($message, $attachment, $name)
            ON CONFLICT (message_id, attachment_id) DO NOTHING;
            """;

        var id = command.Parameters.Add("$attachment", SqliteType.Integer);
        var name = command.Parameters.Add("$name", SqliteType.Text);
        foreach (var attachment in attachments)
        {
            id.Value = attachment.Id;
            name.Value = attachment.Name;
            command.ExecuteNonQuery();
        }
    }
}
