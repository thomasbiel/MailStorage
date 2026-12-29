using System.Globalization;
using Microsoft.Data.Sqlite;

namespace MailStorage;

internal sealed class Pop3ArchiveWriter
{
    private readonly SqliteConnection connection;
    private readonly long accountId;
    private readonly ArchiveMessageWriter messages;

    public Pop3ArchiveWriter(SqliteConnection connection, string mailboxKey, string userName)
    {
        this.connection = connection;
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO accounts (display_name, account_type, pop3_mailbox_key) VALUES ($name, 'pop3', $key)
            ON CONFLICT (pop3_mailbox_key) DO NOTHING;
            SELECT id FROM accounts WHERE pop3_mailbox_key = $key;
            """;

        command.Parameters.AddWithValue("$name", userName);
        command.Parameters.AddWithValue("$key", mailboxKey);
        this.accountId = (long)command.ExecuteScalar()!;
        this.messages = new ArchiveMessageWriter(connection, this.accountId);
    }

    public bool ContainsUid(string uid, SqliteTransaction? transaction = null)
    {
        using var command = this.connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT EXISTS (SELECT 1 FROM pop3_message_uids WHERE account_id = $account AND uidl = $uid);";
        command.Parameters.AddWithValue("$account", this.accountId);
        command.Parameters.AddWithValue("$uid", uid);
        return (long)command.ExecuteScalar()! != 0;
    }

    public bool SaveMessage(byte[] mime, string? uid, DateTimeOffset receivedAt, CancellationToken cancellationToken)
    {
        using var transaction = this.connection.BeginTransaction();
        if (uid is not null && this.ContainsUid(uid, transaction)) return false;

        var (messageId, isNew, metadata) = this.messages.GetOrAdd(
            mime,
            transaction,
            cancellationToken,
            receivedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

        if (isNew)
        {
            this.ApplyRules(messageId, metadata!, transaction);
        }

        if (uid is not null)
        {
            using var command = this.connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO pop3_message_uids (account_id, uidl, message_id) VALUES ($account, $uid, $id);";
            command.Parameters.AddWithValue("$account", this.accountId);
            command.Parameters.AddWithValue("$uid", uid);
            command.Parameters.AddWithValue("$id", messageId);
            command.ExecuteNonQuery();
        }

        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return isNew;
    }

    private void ApplyRules(long messageId, MailMetadata metadata, SqliteTransaction transaction)
    {
        var rules = ArchiveRuleStore.LoadActive(this.connection, this.accountId, transaction);
        var matches = FlagRuleMatcher.Match(rules, this.accountId, metadata);
        foreach (var rule in matches)
        {
            using var command = ArchiveRuleStore.CreateActionCommand(this.connection, transaction, rule);
            command.Parameters["$message"].Value = messageId;
            command.ExecuteNonQuery();
        }
    }
}
