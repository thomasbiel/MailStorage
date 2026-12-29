namespace MailStorage;

internal sealed class ArchiveFlagStore(ArchiveDatabase database)
{
    private readonly ArchiveDatabase database = database;

    public long? Create(string name)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO archive_flags (name, sort_position)
            SELECT $name, COALESCE(MAX(sort_position), 0) + 1 FROM archive_flags WHERE 1
            ON CONFLICT (name) DO NOTHING
            RETURNING id;
            """;

        command.Parameters.AddWithValue("$name", name);
        return (long?)command.ExecuteScalar();
    }

    public ArchiveFlagUpdate Rename(long id, string name)
    {
        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE OR IGNORE archive_flags SET name = $name WHERE id = $id AND name <> $inbox;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$inbox", ArchiveFlagName.Inbox);
        if (command.ExecuteNonQuery() > 0)
        {
            transaction.Commit();
            return ArchiveFlagUpdate.Updated;
        }

        command.CommandText = "SELECT EXISTS (SELECT 1 FROM archive_flags WHERE id = $id AND name <> $inbox);";
        return (long)command.ExecuteScalar()! == 0 ? ArchiveFlagUpdate.NotFound : ArchiveFlagUpdate.NameInUse;
    }

    public bool Delete(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM archive_flags WHERE id = $id AND name <> $inbox;";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$inbox", ArchiveFlagName.Inbox);
        return command.ExecuteNonQuery() > 0;
    }

    public bool SaveOrder(IReadOnlyList<long> ids)
    {
        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT id FROM archive_flags;";
        var existing = new HashSet<long>();
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                existing.Add(rows.GetInt64(0));
            }
        }

        if (existing.Count != ids.Count || !existing.SetEquals(ids)) return false;

        command.CommandText = "UPDATE archive_flags SET sort_position = $position WHERE id = $id;";
        var position = command.Parameters.AddWithValue("$position", 0);
        var id = command.Parameters.AddWithValue("$id", 0L);
        for (var index = 0; index < ids.Count; index++)
        {
            position.Value = index + 1;
            id.Value = ids[index];
            command.ExecuteNonQuery();
        }

        transaction.Commit();
        return true;
    }

    public bool Dissolve(long sourceId, long targetId)
    {
        if (sourceId == targetId) return false;

        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$target", targetId);
        command.Parameters.AddWithValue("$inbox", ArchiveFlagName.Inbox);
        command.CommandText = "SELECT COUNT(*) FROM archive_flags WHERE (id = $source AND name <> $inbox) OR id = $target;";
        const int RequiredFlags = 2;
        if ((long)command.ExecuteScalar()! != RequiredFlags) return false;

        command.CommandText = """
            UPDATE mbox_sources SET flag_id = $target WHERE flag_id = $source;

            INSERT INTO message_flag_assignments (account_id, message_id, flag_id)
            SELECT account_id, message_id, $target
            FROM message_flag_assignments
            WHERE flag_id = $source
            ON CONFLICT (account_id, message_id, flag_id) DO NOTHING;

            DELETE FROM archive_flags WHERE id = $source;
            """;

        command.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }

    public bool DissolveToTrash(long sourceId)
    {
        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$inbox", ArchiveFlagName.Inbox);
        command.CommandText = """
            INSERT INTO message_trash (message_id)
            SELECT message_id FROM message_flags WHERE flag_id = $source AND flag_name <> $inbox
            ON CONFLICT (message_id) DO NOTHING;
            """;

        command.ExecuteNonQuery();
        command.CommandText = "DELETE FROM archive_flags WHERE id = $source AND name <> $inbox;";
        if (command.ExecuteNonQuery() == 0) return false;

        transaction.Commit();
        return true;
    }
}
