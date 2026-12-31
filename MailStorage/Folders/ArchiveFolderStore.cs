namespace MailStorage;

internal sealed class ArchiveFolderStore(ArchiveDatabase database)
{
    private readonly ArchiveDatabase database = database;

    public long? Create(string name)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO archive_folders (name, sort_position)
            SELECT $name, COALESCE(MAX(sort_position), 0) + 1 FROM archive_folders WHERE 1
            ON CONFLICT (name) DO NOTHING
            RETURNING id;
            """;

        command.Parameters.AddWithValue("$name", name);
        return (long?)command.ExecuteScalar();
    }

    public ArchiveFolderUpdate Rename(long id, string name)
    {
        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE OR IGNORE archive_folders SET name = $name WHERE id = $id AND folder_type = $custom;
            """;

        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$custom", (int)FolderType.Custom);
        if (command.ExecuteNonQuery() > 0)
        {
            transaction.Commit();
            return ArchiveFolderUpdate.Updated;
        }

        command.CommandText = "SELECT EXISTS (SELECT 1 FROM archive_folders WHERE id = $id AND folder_type = $custom);";
        return (long)command.ExecuteScalar()! == 0 ? ArchiveFolderUpdate.NotFound : ArchiveFolderUpdate.NameInUse;
    }

    public bool Delete(long id)
    {
        return this.Dissolve(id, null);
    }

    public bool SaveRetention(long id, int? retentionDays)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE archive_folders SET retention_days = $days WHERE id = $id;";
        command.Parameters.AddWithValue("$days", (object?)retentionDays ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    public bool SaveOrder(IReadOnlyList<long> ids)
    {
        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT id FROM archive_folders WHERE folder_type IS NOT $trash;";
        command.Parameters.AddWithValue("$trash", (int)FolderType.Trash);
        var existing = new HashSet<long>();
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                existing.Add(rows.GetInt64(0));
            }
        }

        if (existing.Count != ids.Count || !existing.SetEquals(ids)) return false;

        command.CommandText = "UPDATE archive_folders SET sort_position = $position WHERE id = $id;";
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

    public bool Dissolve(long sourceId, long? targetId)
    {
        if (sourceId == targetId) return false;

        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$source", sourceId);
        command.Parameters.AddWithValue("$target", (object?)targetId ?? DBNull.Value);
        command.Parameters.AddWithValue("$inbox", (int)FolderType.Inbox);
        command.Parameters.AddWithValue("$custom", (int)FolderType.Custom);
        command.CommandText = """
            SELECT id FROM archive_folders
            WHERE (id = $target OR ($target IS NULL AND folder_type = $inbox))
              AND EXISTS (SELECT 1 FROM archive_folders WHERE id = $source AND folder_type = $custom);
            """;

        if (command.ExecuteScalar() is not long destination) return false;

        command.Parameters["$target"].Value = destination;
        command.CommandText = """
            UPDATE messages SET folder_id = $target WHERE folder_id = $source;
            UPDATE mbox_sources SET folder_id = $target WHERE folder_id = $source;
            DELETE FROM archive_folders WHERE id = $source;
            """;

        command.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }
}
