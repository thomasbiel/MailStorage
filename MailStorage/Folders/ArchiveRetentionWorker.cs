using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MailStorage;

internal sealed class ArchiveRetentionWorker(
    ArchiveDatabase database,
    ILogger<ArchiveRetentionWorker> logger,
    ArchiveChangeNotifier notifier)
    : BackgroundService
{
    private const int BatchSize = 256;
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private readonly ArchiveDatabase database = database;
    private readonly ILogger<ArchiveRetentionWorker> logger = logger;
    private readonly ArchiveChangeNotifier notifier = notifier;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var deleted = this.Purge(DateTimeOffset.UtcNow, stoppingToken);
                if (deleted > 0)
                {
                    this.logger.LogInformation("Retention cleanup deleted {MessageCount} expired messages.", deleted);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                this.logger.LogError(exception, "Retention cleanup failed. Retrying later.");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    internal int Purge(DateTimeOffset now, CancellationToken cancellationToken)
    {
        using var connection = this.database.OpenConnection();
        var folders = ReadRetentionFolders(connection);
        var deleted = 0;
        foreach (var (folderId, retentionDays) in folders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var cutoff = now.ToUniversalTime()
                .AddDays(-retentionDays)
                .ToString("O", CultureInfo.InvariantCulture);
            deleted += DeleteExpiredMessages(connection, folderId, cutoff, cancellationToken);
        }

        if (deleted > 0)
        {
            this.notifier.NotifyMessagesChanged();
            cancellationToken.ThrowIfCancellationRequested();
            IncrementalVacuum(connection);
        }

        return deleted;
    }

    private static void IncrementalVacuum(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA incremental_vacuum;";
        command.ExecuteNonQuery();
    }

    private static IReadOnlyList<(long FolderId, int RetentionDays)> ReadRetentionFolders(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, retention_days FROM archive_folders
            WHERE retention_days IS NOT NULL
            ORDER BY id;
            """;

        using var rows = command.ExecuteReader();
        var folders = new List<(long, int)>();
        while (rows.Read())
        {
            folders.Add((rows.GetInt64(0), rows.GetInt32(1)));
        }

        return folders;
    }

    private static int DeleteExpiredMessages(
        SqliteConnection connection,
        long folderId,
        string cutoff,
        CancellationToken cancellationToken)
    {
        var deleted = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var transaction = connection.BeginTransaction();
            var ids = FindExpiredIds(connection, transaction, folderId, cutoff);
            if (ids.Count == 0)
            {
                return deleted;
            }

            ArchiveDeletedPop3Uids(connection, transaction, ids);
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = """
                    DELETE FROM messages
                    WHERE id IN (SELECT value FROM json_each($messageIds));
                    """;
                command.Parameters.AddWithValue("$messageIds", JsonSerializer.Serialize(ids));
                deleted += command.ExecuteNonQuery();
            }

            transaction.Commit();
            if (ids.Count < BatchSize)
            {
                return deleted;
            }
        }
    }

    private static IReadOnlyList<long> FindExpiredIds(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long folderId,
        string cutoff)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT m.id FROM messages AS m
            WHERE m.folder_id = $folder
              AND COALESCE(m.received_at, m.message_date) IS NOT NULL
              AND julianday(COALESCE(m.received_at, m.message_date)) < julianday($cutoff)
            ORDER BY m.id
            LIMIT $limit;
            """;

        command.Parameters.AddWithValue("$folder", folderId);
        command.Parameters.AddWithValue("$cutoff", cutoff);
        command.Parameters.AddWithValue("$limit", BatchSize);
        using var rows = command.ExecuteReader();
        var ids = new List<long>();
        while (rows.Read())
        {
            ids.Add(rows.GetInt64(0));
        }

        return ids;
    }

    private static void ArchiveDeletedPop3Uids(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IReadOnlyList<long> messageIds)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO deleted_pop3_uids (account_id, uidl)
            SELECT account_id, uidl FROM pop3_message_uids
            WHERE message_id IN (SELECT value FROM json_each($messageIds));
            """;

        command.Parameters.AddWithValue("$messageIds", JsonSerializer.Serialize(messageIds));
        command.ExecuteNonQuery();
    }
}
