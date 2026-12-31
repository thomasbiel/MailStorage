namespace MailStorage;

internal sealed class ArchiveImportCommand(ArchiveDatabase database)
{
    public const string CommandName = "--import-mbox";
    private const string AccountName = "Thunderbird";
    private readonly ArchiveDatabase database = database;

    public int Run(ReadOnlySpan<string> paths, TextWriter output, TextWriter errors)
    {
        if (paths.IsEmpty)
        {
            errors.WriteLine($"Usage: MailStorage {CommandName} <mbox> [<mbox> ...]");
            return 1;
        }

        foreach (var path in paths)
        {
            if (!File.Exists(path))
            {
                errors.WriteLine($"Mbox file not found: {path}");
                return 1;
            }
        }

        var accountId = this.GetArchiveAccount();
        var importer = new MboxImporter(this.database);
        foreach (var path in paths)
        {
            var count = importer.Import(accountId, path);
            output.WriteLine($"{Path.GetFileName(path)}: {count} new messages.");
        }

        return 0;
    }

    private long GetArchiveAccount()
    {
        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO accounts (display_name, account_type)
            SELECT $name, 'archive'
            WHERE NOT EXISTS (SELECT 1 FROM accounts WHERE display_name = $name AND account_type = 'archive');
            SELECT id FROM accounts WHERE display_name = $name AND account_type = 'archive' ORDER BY id LIMIT 1;
            """;

        command.Parameters.AddWithValue("$name", AccountName);
        var accountId = (long)command.ExecuteScalar()!;
        transaction.Commit();
        return accountId;
    }
}
