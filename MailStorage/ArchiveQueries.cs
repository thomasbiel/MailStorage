using System.Globalization;
using Microsoft.Data.Sqlite;
using MimeKit;

namespace MailStorage;

internal sealed class ArchiveQueries(ArchiveDatabase database)
{
    public const int PageSize = 25;
    private static readonly StringComparer TextOrder = StringComparer.Create(
        CultureInfo.GetCultureInfo("de-DE"), ignoreCase: true);

    private const string ListFilter = """
        FROM messages AS m
        WHERE EXISTS (SELECT 1 FROM message_trash AS t WHERE t.message_id = m.id) = $trash
        AND ($trash = 1 OR $flag IS NULL OR m.id IN (
            SELECT message_id FROM message_flags WHERE flag_name = $flag
        ) OR ($flag = $inbox COLLATE NOCASE AND m.id NOT IN (SELECT message_id FROM message_flags)))
        AND ($search IS NULL OR m.id IN (SELECT rowid FROM message_search WHERE message_search MATCH $search))
        """;

    private readonly ArchiveDatabase database = database;

    public IReadOnlyList<ArchiveFlag> GetFlags()
    {
        using var connection = this.OpenReadConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            WITH unflagged AS (
                SELECT COUNT(*) AS total, COUNT(*) FILTER (WHERE reads.message_id IS NULL) AS unread
                FROM messages AS m
                LEFT JOIN message_reads AS reads ON reads.message_id = m.id
                WHERE m.id NOT IN (SELECT message_id FROM message_flags)
                  AND NOT EXISTS (SELECT 1 FROM message_trash AS t WHERE t.message_id = m.id)
            )
            SELECT flag.id, flag.name,
                   COUNT(flags.message_id) + CASE WHEN flag.name = $inbox THEN unflagged.total ELSE 0 END,
                   COUNT(flags.message_id) FILTER (WHERE reads.message_id IS NULL)
                       + CASE WHEN flag.name = $inbox THEN unflagged.unread ELSE 0 END
            FROM archive_flags AS flag
            CROSS JOIN unflagged
            LEFT JOIN message_flags AS flags ON flags.flag_id = flag.id
                AND NOT EXISTS (SELECT 1 FROM message_trash AS t WHERE t.message_id = flags.message_id)
            LEFT JOIN message_reads AS reads ON reads.message_id = flags.message_id
            GROUP BY flag.id
            ORDER BY flag.sort_position, flag.name COLLATE archive_text, flag.name;
            SELECT COUNT(*), COUNT(*) FILTER (WHERE reads.message_id IS NULL)
            FROM message_trash AS trash
            LEFT JOIN message_reads AS reads ON reads.message_id = trash.message_id;
            """;

        command.Parameters.AddWithValue("$inbox", ArchiveFlagName.Inbox);
        using var rows = command.ExecuteReader();
        var flags = new List<ArchiveFlag>();
        while (rows.Read())
        {
            flags.Add(new ArchiveFlag(
                rows.GetString(1),
                rows.GetInt64(2),
                rows.GetInt64(3),
                Id: rows.GetInt64(0)));
        }

        rows.NextResult();
        if (rows.Read())
        {
            flags.Add(new ArchiveFlag(
                ArchiveFlagName.Trash,
                rows.GetInt64(0),
                rows.GetInt64(1),
                IsTrash: true));
        }

        return flags;
    }

    public IReadOnlyList<ArchiveAccount> GetAccounts()
    {
        using var connection = this.OpenReadConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, display_name, account_type, last_fetch_at, last_fetch_status
            FROM accounts
            ORDER BY display_name COLLATE archive_text, id;
            """;

        using var rows = command.ExecuteReader();
        var accounts = new List<ArchiveAccount>();
        while (rows.Read())
        {
            accounts.Add(new ArchiveAccount(
                rows.GetInt64(0),
                rows.GetString(1),
                rows.GetString(2),
                rows.IsDBNull(3) ? null : rows.GetString(3),
                rows.IsDBNull(4) ? null : rows.GetString(4)));
        }

        return accounts;
    }

    public (IReadOnlyList<ArchiveMessage> Messages, long Total) ListMessages(ArchiveListQuery query)
    {
        var sort = query.Sort switch
        {
            "subject" => "m.subject COLLATE archive_text",
            "sender" => "m.sender COLLATE archive_text",
            "sizeBytes" => "size_bytes",
            _ => "display_date"
        };

        var direction = query.Direction == "asc" ? "ASC" : "DESC";
        var nullsLast = sort is "display_date" or "size_bytes" ? $"{sort} IS NULL, " : string.Empty;
        using var connection = this.OpenReadConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$trash", query.Trash == true);
        var flag = string.Equals(query.Flag, ArchiveFlagName.Inbox, StringComparison.OrdinalIgnoreCase)
            ? ArchiveFlagName.Inbox
            : query.Flag;

        command.Parameters.AddWithValue("$flag", (object?)flag ?? DBNull.Value);
        command.Parameters.AddWithValue("$inbox", ArchiveFlagName.Inbox);
        command.Parameters.AddWithValue("$search", (object?)CreateSearchExpression(query.Search) ?? DBNull.Value);
        command.CommandText = $"SELECT COUNT(*) {ListFilter};";
        var total = (long)command.ExecuteScalar()!;

        command.CommandText = $"""
            SELECT m.id, m.subject, m.sender, COALESCE(m.received_at, m.message_date) AS display_date,
                   EXISTS (SELECT 1 FROM message_reads AS r WHERE r.message_id = m.id),
                   (SELECT length(raw.mime) FROM message_raw AS raw WHERE raw.message_id = m.id) AS size_bytes
            {ListFilter}
            ORDER BY {nullsLast}{sort} {direction}, m.id {direction}
            LIMIT $limit OFFSET $offset;
            """;

        command.Parameters.AddWithValue("$limit", PageSize);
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
                   m.recipients, m.body_text,
                   EXISTS (SELECT 1 FROM message_trash AS t WHERE t.message_id = m.id),
                   EXISTS (SELECT 1 FROM message_raw WHERE message_id = m.id) AND NOT EXISTS (
                       SELECT 1 FROM message_attachment_index WHERE message_id = m.id
                   )
            FROM messages AS m WHERE m.id = $id;
            SELECT flag_name FROM message_flags
            WHERE message_id = $id ORDER BY flag_name COLLATE archive_text, flag_name;
            SELECT attachment_id, file_name FROM message_attachments WHERE message_id = $id ORDER BY attachment_id;
            """;

        command.Parameters.AddWithValue("$id", id);
        using var rows = command.ExecuteReader();
        if (!rows.Read()) return null;

        var message = ReadMessage(rows);
        var recipients = rows.GetString(6);
        var body = rows.GetString(7);
        var isTrashed = rows.GetBoolean(8);
        var attachmentsPending = rows.GetBoolean(9);
        var flags = new List<string>();
        rows.NextResult();
        while (rows.Read())
        {
            flags.Add(rows.GetString(0));
        }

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
            flags,
            isTrashed,
            attachments,
            attachmentsPending);
    }

    public byte[]? GetOriginal(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT mime FROM message_raw WHERE message_id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return (byte[]?)command.ExecuteScalar();
    }

    public bool AssignFlag(long id, string flag)
    {
        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT EXISTS (
                SELECT 1 FROM messages AS m WHERE m.id = $id
                AND NOT EXISTS (SELECT 1 FROM message_trash AS t WHERE t.message_id = m.id)
            )
              AND EXISTS (SELECT 1 FROM archive_flags WHERE name = $flag);
            """;

        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$flag", flag);
        if ((long)command.ExecuteScalar()! == 0) return false;

        command.CommandText = """
            INSERT INTO message_flag_assignments (account_id, message_id, flag_id)
            SELECT m.account_id, m.id, flag.id
            FROM messages AS m CROSS JOIN archive_flags AS flag
            WHERE m.id = $id AND flag.name = $flag AND NOT EXISTS (
                SELECT 1 FROM message_flags AS f
                WHERE f.account_id = m.account_id AND f.message_id = m.id AND f.flag_id = flag.id
            );
            """;

        command.ExecuteNonQuery();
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
            INSERT INTO message_trash (message_id)
            SELECT id FROM messages WHERE id = $id
            ON CONFLICT (message_id) DO NOTHING;
            SELECT EXISTS (SELECT 1 FROM message_trash WHERE message_id = $id);
            """;

        command.Parameters.AddWithValue("$id", id);
        return (long)command.ExecuteScalar()! != 0;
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
            row.IsDBNull(5) ? null : row.GetInt64(5));
    }

    private static string? CreateSearchExpression(string? search)
    {
        var words = search?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words is { Length: > 0 }
            ? string.Join(" ", words.Select(word => "\"" + word.Replace("\"", "\"\"") + "\""))
            : null;
    }
}
