using Microsoft.Data.Sqlite;

namespace MailStorage;

internal sealed class ArchiveAccountStore(ArchiveDatabase database)
{
    internal const string AccountSelect = """
        SELECT id, display_name, account_type, last_fetch_at, last_fetch_status,
               pop3_host, pop3_port, pop3_socket_options, pop3_user_name,
               smtp_host, smtp_port, smtp_socket_options, pop3_retention_months, pop3_poll_interval_minutes
        FROM accounts
        """;

    private readonly ArchiveDatabase database = database;

    public IReadOnlyList<ArchiveAccount> GetAll()
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = AccountSelect + " ORDER BY display_name COLLATE NOCASE, id;";
        return ReadAccounts(command);
    }

    public IReadOnlyList<ArchiveAccount> GetFetchAccounts()
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = AccountSelect + """
             WHERE account_type = 'pop3'
               AND pop3_host IS NOT NULL AND pop3_port IS NOT NULL
               AND pop3_socket_options IS NOT NULL AND pop3_user_name IS NOT NULL
             ORDER BY id;
            """;
        return ReadAccounts(command);
    }

    public ArchiveAccount? GetAccount(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = AccountSelect + " WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return ReadAccounts(command).SingleOrDefault();
    }

    public ArchiveAccount? GetOutgoingAccount()
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = AccountSelect + """
             WHERE account_type = 'pop3'
               AND smtp_host IS NOT NULL AND smtp_port IS NOT NULL AND smtp_socket_options IS NOT NULL
               AND pop3_user_name IS NOT NULL
             ORDER BY id
             LIMIT 1;
            """;
        return ReadAccounts(command).SingleOrDefault();
    }

    public (ArchiveAccountSaveStatus Status, ArchiveAccount? Account) Create(ArchiveAccountInput input)
    {
        if (ArchiveAccountValidator.Validate(input) is not { } account)
        {
            return (ArchiveAccountSaveStatus.Invalid, null);
        }

        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        if (this.MailboxKeyInUse(connection, transaction, account.Pop3MailboxKey, null))
        {
            return (ArchiveAccountSaveStatus.Conflict, null);
        }

        long id;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO accounts (
                    display_name, account_type, pop3_mailbox_key,
                    pop3_host, pop3_port, pop3_socket_options, pop3_user_name,
                    smtp_host, smtp_port, smtp_socket_options, pop3_retention_months, pop3_poll_interval_minutes
                )
                VALUES (
                    $name, $type, $key,
                    $pop3Host, $pop3Port, $pop3Socket, $pop3User,
                    $smtpHost, $smtpPort, $smtpSocket, $pop3Retention, $pop3PollInterval
                )
                RETURNING id;
                """;

            AddAccountParameters(command, account);
            id = (long)command.ExecuteScalar()!;
        }

        var saved = ReadAccount(connection, transaction, id)!;
        transaction.Commit();
        return (ArchiveAccountSaveStatus.Saved, saved);
    }

    public (ArchiveAccountSaveStatus Status, ArchiveAccount? Account) Update(long id, ArchiveAccountInput input)
    {
        if (ArchiveAccountValidator.Validate(input) is not { } account)
        {
            return (ArchiveAccountSaveStatus.Invalid, null);
        }

        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var existing = ReadAccount(connection, transaction, id);
        if (existing is null) return (ArchiveAccountSaveStatus.NotFound, null);

        if (this.MailboxKeyInUse(connection, transaction, account.Pop3MailboxKey, id))
        {
            return (ArchiveAccountSaveStatus.Conflict, null);
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE accounts
                SET display_name = $name,
                    account_type = $type,
                    pop3_mailbox_key = $key,
                    pop3_host = $pop3Host,
                    pop3_port = $pop3Port,
                    pop3_socket_options = $pop3Socket,
                    pop3_user_name = $pop3User,
                    smtp_host = $smtpHost,
                    smtp_port = $smtpPort,
                    smtp_socket_options = $smtpSocket,
                    pop3_retention_months = $pop3Retention,
                    pop3_poll_interval_minutes = $pop3PollInterval
                WHERE id = $id;
                """;

            command.Parameters.AddWithValue("$id", id);
            AddAccountParameters(command, account, existing);
            command.ExecuteNonQuery();
        }

        var saved = ReadAccount(connection, transaction, id)!;
        transaction.Commit();
        return (ArchiveAccountSaveStatus.Saved, saved);
    }

    public bool Delete(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM accounts WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    public void UpdateFetchStatus(long accountId, string status, DateTimeOffset at)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE accounts
            SET last_fetch_at = $at, last_fetch_status = $status
            WHERE id = $id;
            """;

        command.Parameters.AddWithValue("$at", at.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$id", accountId);
        command.ExecuteNonQuery();
    }

    public void ClearFetchStatus(long accountId)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE accounts SET last_fetch_status = NULL WHERE id = $id;";
        command.Parameters.AddWithValue("$id", accountId);
        command.ExecuteNonQuery();
    }

    private bool MailboxKeyInUse(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string? mailboxKey,
        long? excludeId)
    {
        if (mailboxKey is null) return false;

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT EXISTS (
                SELECT 1 FROM accounts
                WHERE pop3_mailbox_key = $key AND ($excludeId IS NULL OR id <> $excludeId)
            );
            """;
        command.Parameters.AddWithValue("$key", mailboxKey);
        command.Parameters.AddWithValue("$excludeId", (object?)excludeId ?? DBNull.Value);
        return (long)command.ExecuteScalar()! != 0;
    }

    private static ArchiveAccount? ReadAccount(SqliteConnection connection, SqliteTransaction transaction, long id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = AccountSelect + " WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return ReadAccounts(command).SingleOrDefault();
    }

    internal static IReadOnlyList<ArchiveAccount> ReadAccounts(SqliteCommand command)
    {
        using var rows = command.ExecuteReader();
        var accounts = new List<ArchiveAccount>();
        while (rows.Read())
        {
            accounts.Add(new ArchiveAccount(
                rows.GetInt64(0),
                rows.GetString(1),
                rows.GetString(2),
                rows.IsDBNull(3) ? null : rows.GetString(3),
                rows.IsDBNull(4) ? null : rows.GetString(4),
                rows.IsDBNull(5) ? null : rows.GetString(5),
                rows.IsDBNull(6) ? null : rows.GetInt32(6),
                rows.IsDBNull(7) ? null : rows.GetString(7),
                rows.IsDBNull(8) ? null : rows.GetString(8),
                rows.IsDBNull(9) ? null : rows.GetString(9),
                rows.IsDBNull(10) ? null : rows.GetInt32(10),
                rows.IsDBNull(11) ? null : rows.GetString(11),
                rows.IsDBNull(12) ? null : rows.GetInt32(12),
                rows.IsDBNull(13) ? null : rows.GetInt32(13)));
        }

        return accounts;
    }

    private static void AddAccountParameters(
        SqliteCommand command,
        ValidatedAccount account,
        ArchiveAccount? existing = null)
    {
        command.Parameters.AddWithValue("$name", account.DisplayName);
        command.Parameters.AddWithValue("$type", account.AccountType);
        command.Parameters.AddWithValue("$key", (object?)account.Pop3MailboxKey ?? DBNull.Value);
        command.Parameters.AddWithValue("$pop3Host", (object?)account.Pop3Host ?? DBNull.Value);
        command.Parameters.AddWithValue("$pop3Port", (object?)account.Pop3Port ?? DBNull.Value);
        command.Parameters.AddWithValue("$pop3Socket", (object?)account.Pop3SocketOptions ?? DBNull.Value);
        command.Parameters.AddWithValue("$pop3User", (object?)account.Pop3UserName ?? DBNull.Value);
        command.Parameters.AddWithValue("$smtpHost", (object?)account.SmtpHost ?? DBNull.Value);
        command.Parameters.AddWithValue("$smtpPort", (object?)account.SmtpPort ?? DBNull.Value);
        command.Parameters.AddWithValue("$smtpSocket", (object?)account.SmtpSocketOptions ?? DBNull.Value);
        command.Parameters.AddWithValue("$pop3Retention", (object?)ResolvePop3Retention(account, existing) ?? DBNull.Value);
        command.Parameters.AddWithValue("$pop3PollInterval",
            (object?)ResolvePop3PollInterval(account, existing) ?? DBNull.Value);
    }

    private static int? ResolvePop3PollInterval(ValidatedAccount account, ArchiveAccount? existing)
    {
        return account.AccountType == "pop3"
            ? account.Pop3PollIntervalMinutes ?? existing?.Pop3PollIntervalMinutes
                ?? ArchiveAccountValidator.DefaultPop3PollIntervalMinutes
            : null;
    }

    private static int? ResolvePop3Retention(ValidatedAccount account, ArchiveAccount? existing)
    {
        if (account.AccountType != "pop3" || account.Pop3RetentionMonths == ArchiveAccountValidator.DisabledPop3Retention)
        {
            return null;
        }

        return account.Pop3RetentionMonths ?? (existing?.AccountType == "pop3"
            ? existing.Pop3RetentionMonths
            : ArchiveAccountValidator.DefaultPop3RetentionMonths);
    }
}
