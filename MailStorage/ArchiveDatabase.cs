using Microsoft.Data.Sqlite;

namespace MailStorage;

public sealed class ArchiveDatabase
{
    private static readonly string[] Migrations =
    [
        "001_Initial.sql",
        "002_ReceivedAt.sql",
        "003_MessageFlags.sql",
        "004_MessageReads.sql",
        "005_MessageTrash.sql",
        "006_ArchiveFlags.sql",
        "007_FlagOrder.sql",
        "008_MessageAttachments.sql",
        "009_Inbox.sql",
        "010_FlagRules.sql",
        "011_RuleTrashTargets.sql",
        "012_RuleReadAction.sql"
    ];

    private readonly string connectionString;

    public ArchiveDatabase(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        var settings = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(databasePath),
            ForeignKeys = true,
            Pooling = false
        };

        this.connectionString = settings.ConnectionString;
    }

    public SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(this.connectionString);
        try
        {
            connection.Open();
            Migrate(connection);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void Migrate(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var version = (long)command.ExecuteScalar()!;

        if (version == Migrations.Length) return;

        using var transaction = connection.BeginTransaction();
        command.Transaction = transaction;
        version = (long)command.ExecuteScalar()!;
        if (version < 0 || version > Migrations.Length)
        {
            throw new InvalidOperationException($"Unsupported archive schema version {version}.");
        }

        for (var index = (int)version; index < Migrations.Length; index++)
        {
            var resource = $"MailStorage.Migrations.{Migrations[index]}";
            using var script = typeof(ArchiveDatabase).Assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"Missing database migration {resource}.");

            using var reader = new StreamReader(script);
            command.CommandText = reader.ReadToEnd();
            command.ExecuteNonQuery();
        }

        transaction.Commit();
        if (version == 0)
        {
            command.Transaction = null;
            command.CommandText = "PRAGMA journal_mode = WAL;";
            command.ExecuteScalar();
        }
    }
}
