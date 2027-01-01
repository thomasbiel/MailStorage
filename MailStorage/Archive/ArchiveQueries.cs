using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MimeKit;

namespace MailStorage;

internal sealed class ArchiveQueries(ArchiveDatabase database)
{
    public const int PageSize = 25;
    public const int MaxPageSize = 250;
    private static readonly StringComparer TextOrder = StringComparer.Create(
        CultureInfo.GetCultureInfo("de-DE"), ignoreCase: true);

    private const string ListFilter = """
        FROM messages AS m
        JOIN archive_folders AS folder ON folder.id = m.folder_id
        WHERE CASE
            WHEN $folderId IS NOT NULL THEN folder.id = $folderId
            WHEN $systemFolder IS NOT NULL THEN folder.folder_type = $systemFolder
            ELSE folder.folder_type IS NOT $trash
        END
        AND ($search IS NULL OR m.id IN (SELECT rowid FROM message_search WHERE message_search MATCH $search))
        """;

    private readonly ArchiveDatabase database = database;

    public IReadOnlyList<ArchiveFolder> GetFolders()
    {
        using var connection = this.OpenReadConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT folder.id, folder.name, COUNT(m.id),
                   COUNT(m.id) FILTER (WHERE reads.message_id IS NULL), folder.folder_type,
                   folder.retention_days
            FROM archive_folders AS folder
            LEFT JOIN messages AS m ON m.folder_id = folder.id
            LEFT JOIN message_reads AS reads ON reads.message_id = m.id
            GROUP BY folder.id
            ORDER BY folder.folder_type IS $trash, folder.sort_position, folder.name COLLATE archive_text, folder.name;
            """;

        command.Parameters.AddWithValue("$trash", (int)FolderType.Trash);
        using var rows = command.ExecuteReader();
        var folders = new List<ArchiveFolder>();
        while (rows.Read())
        {
            folders.Add(new ArchiveFolder(
                rows.GetInt64(0),
                rows.GetString(1),
                rows.GetInt64(2),
                rows.GetInt64(3),
                (FolderType)rows.GetInt32(4),
                rows.IsDBNull(5) ? null : rows.GetInt32(5)));
        }

        return folders;
    }

    public IReadOnlyList<ArchiveAccount> GetAccounts()
    {
        using var connection = this.OpenReadConnection();
        using var command = connection.CreateCommand();
        command.CommandText = ArchiveAccountStore.AccountSelect + " ORDER BY display_name COLLATE archive_text, id;";
        return ArchiveAccountStore.ReadAccounts(command);
    }

    public (IReadOnlyList<ArchiveMessage> Messages, long Total) ListMessages(
        ArchiveListQuery query,
        FolderType? systemFolderType = null)
    {
        const string senderDisplay = "(CASE WHEN folder.folder_type = $sent THEN m.recipients ELSE m.sender END)";
        var sort = query.Sort switch
        {
            "subject" => "m.subject COLLATE archive_text",
            "sender" => $"{senderDisplay} COLLATE archive_text",
            "sizeBytes" => "size_bytes",
            "hasAttachments" => "has_attachments",
            _ => "display_date"
        };

        var direction = query.Direction == "asc" ? "ASC" : "DESC";
        var nullsLast = sort is "display_date" or "size_bytes" ? $"{sort} IS NULL, " : string.Empty;
        using var connection = this.OpenReadConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$trash", (int)FolderType.Trash);
        command.Parameters.AddWithValue("$sent", (int)FolderType.Sent);
        var folderId = query.FolderId;
        if (folderId is null && systemFolderType is null && query.Folder is { } legacyName)
        {
            folderId = this.GetFolders().FirstOrDefault(folder =>
                string.Equals(folder.Name, legacyName, StringComparison.OrdinalIgnoreCase))?.Id ?? 0;
        }

        command.Parameters.AddWithValue("$folderId", (object?)folderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$systemFolder", (object?)(int?)systemFolderType ?? DBNull.Value);
        command.Parameters.AddWithValue("$search", (object?)CreateSearchExpression(query.Search) ?? DBNull.Value);
        command.CommandText = $"SELECT COUNT(*) {ListFilter};";
        var total = (long)command.ExecuteScalar()!;

        command.CommandText = $"""
            SELECT m.id, m.subject, {senderDisplay} AS sender,
                   COALESCE(m.received_at, m.message_date) AS display_date,
                   EXISTS (SELECT 1 FROM message_reads AS r WHERE r.message_id = m.id),
                   (SELECT length(raw.mime) FROM message_raw AS raw WHERE raw.message_id = m.id) AS size_bytes,
                   EXISTS (SELECT 1 FROM message_attachments AS a WHERE a.message_id = m.id) AS has_attachments
            {ListFilter}
            ORDER BY {nullsLast}{sort} {direction}, m.id {direction}
            LIMIT $limit OFFSET $offset;
            """;

        command.Parameters.AddWithValue("$limit", query.Limit ?? PageSize);
        command.Parameters.AddWithValue("$offset", query.Offset ?? 0);
        using var rows = command.ExecuteReader();
        var messages = new List<ArchiveMessage>();
        while (rows.Read())
        {
            messages.Add(ReadMessage(rows));
        }

        return (messages, total);
    }

    public ArchiveMessageDetail? GetMessage(long id)
    {
        using var connection = this.OpenReadConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT m.id, m.subject, m.sender, COALESCE(m.received_at, m.message_date),
                   EXISTS (SELECT 1 FROM message_reads AS r WHERE r.message_id = m.id),
                   (SELECT length(raw.mime) FROM message_raw AS raw WHERE raw.message_id = m.id),
                   EXISTS (SELECT 1 FROM message_attachments AS a WHERE a.message_id = m.id),
                   m.recipients, m.body_text,
                   folder.name, folder.id, folder.folder_type,
                   EXISTS (SELECT 1 FROM message_raw WHERE message_id = m.id) AND NOT EXISTS (
                       SELECT 1 FROM message_attachment_index WHERE message_id = m.id
                   )
            FROM messages AS m JOIN archive_folders AS folder ON folder.id = m.folder_id
            WHERE m.id = $id;
            SELECT attachment_id, file_name FROM message_attachments WHERE message_id = $id ORDER BY attachment_id;
            """;

        command.Parameters.AddWithValue("$id", id);
        using var rows = command.ExecuteReader();
        if (!rows.Read()) return null;

        var message = ReadMessage(rows);
        var recipients = rows.GetString(7);
        var body = rows.GetString(8);
        var folder = rows.GetString(9);
        var folderId = rows.GetInt64(10);
        var folderType = (FolderType)rows.GetInt32(11);
        var attachmentsPending = rows.GetBoolean(12);
        var attachments = new List<ArchiveAttachment>();
        rows.NextResult();
        while (rows.Read())
        {
            attachments.Add(new ArchiveAttachment(rows.GetInt32(0), rows.GetString(1)));
        }

        return new ArchiveMessageDetail(
            message,
            recipients,
            body,
            folder,
            folderId,
            folderType,
            attachments,
            attachmentsPending);
    }

    public MessageRuleSource? GetRuleSource(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT subject, sender, recipients, body_text FROM messages WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        using var row = command.ExecuteReader();
        return row.Read()
            ? new MessageRuleSource(
                row.GetString(0),
                MailMetadata.ReadAddresses(row.GetString(1)),
                MailMetadata.ReadAddresses(row.GetString(2)),
                row.GetString(3))
            : null;
    }

    public byte[]? GetOriginal(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT mime FROM message_raw WHERE message_id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return (byte[]?)command.ExecuteScalar();
    }

    public ArchiveMessageDocument? GetMessageDocument(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT m.subject, m.body_text, raw.mime
            FROM messages AS m
            LEFT JOIN message_raw AS raw ON raw.message_id = m.id
            WHERE m.id = $id;
            """;
        command.Parameters.AddWithValue("$id", id);
        using var row = command.ExecuteReader();
        return row.Read()
            ? new ArchiveMessageDocument(
                row.GetString(0),
                row.GetString(1),
                row.IsDBNull(2) ? null : (byte[])row.GetValue(2))
            : null;
    }

    public bool MoveToFolder(long id, long folderId)
    {
        return this.MoveToFolder([id], folderId);
    }

    public bool MoveToFolder(IReadOnlyList<long> messageIds, long folderId)
    {
        var ids = messageIds.Distinct().ToArray();
        if (ids.Length == 0) return false;

        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE messages
            SET folder_id = target.id
            FROM archive_folders AS target
            WHERE messages.id IN (SELECT value FROM json_each($messageIds)) AND target.id = $folderId;
            """;

        command.Parameters.AddWithValue("$messageIds", JsonSerializer.Serialize(ids));
        command.Parameters.AddWithValue("$folderId", folderId);
        if (command.ExecuteNonQuery() != ids.Length) return false;

        transaction.Commit();
        return true;
    }

    public bool MarkRead(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO message_reads (message_id)
            SELECT id FROM messages WHERE id = $id
            ON CONFLICT (message_id) DO NOTHING;
            SELECT EXISTS (SELECT 1 FROM message_reads WHERE message_id = $id);
            """;

        command.Parameters.AddWithValue("$id", id);
        return (long)command.ExecuteScalar()! != 0;
    }

    public bool MarkUnread(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM message_reads WHERE message_id = $id;
            SELECT EXISTS (SELECT 1 FROM messages WHERE id = $id);
            """;

        command.Parameters.AddWithValue("$id", id);
        return (long)command.ExecuteScalar()! != 0;
    }

    public bool SetRead(IReadOnlyList<long> messageIds, bool isRead)
    {
        var ids = messageIds.Distinct().ToArray();
        if (ids.Length == 0) return false;

        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM messages WHERE id IN (SELECT value FROM json_each($messageIds));";
        command.Parameters.AddWithValue("$messageIds", JsonSerializer.Serialize(ids));
        if ((long)command.ExecuteScalar()! != ids.Length) return false;

        command.CommandText = isRead
            ? """
              INSERT INTO message_reads (message_id)
              SELECT id FROM messages WHERE id IN (SELECT value FROM json_each($messageIds))
              ON CONFLICT (message_id) DO NOTHING;
              """
            : "DELETE FROM message_reads WHERE message_id IN (SELECT value FROM json_each($messageIds));";

        command.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }

    public HeaderList? GetOriginalHeaders(long id, CancellationToken cancellationToken)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS (SELECT 1 FROM message_raw WHERE message_id = $id);";
        command.Parameters.AddWithValue("$id", id);
        if ((long)command.ExecuteScalar()! == 0) return null;

        using var stream = new SqliteBlob(connection, "message_raw", "mime", id, readOnly: true);
        try
        {
            return HeaderList.Load(stream, cancellationToken);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public bool MoveToTrash(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE messages
            SET folder_id = (SELECT id FROM archive_folders WHERE folder_type = $trash)
            WHERE id = $id;
            """;

        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$trash", (int)FolderType.Trash);
        return command.ExecuteNonQuery() > 0;
    }

    private SqliteConnection OpenReadConnection()
    {
        var connection = this.database.OpenConnection();
        connection.CreateCollation("archive_text", TextOrder.Compare);
        return connection;
    }

    private static ArchiveMessage ReadMessage(SqliteDataReader row)
    {
        return new ArchiveMessage(
            row.GetInt64(0),
            row.GetString(1),
            row.GetString(2),
            row.IsDBNull(3) ? null : row.GetString(3),
            row.GetBoolean(4),
            row.IsDBNull(5) ? null : row.GetInt64(5),
            row.GetBoolean(6));
    }

    private static string? CreateSearchExpression(string? search)
    {
        var words = search?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words is { Length: > 0 }
            ? string.Join(" ", words.Select(word => "\"" + word.Replace("\"", "\"\"") + "\""))
            : null;
    }
}
