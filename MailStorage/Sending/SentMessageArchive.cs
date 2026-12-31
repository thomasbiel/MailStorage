using System.Globalization;

namespace MailStorage;

internal sealed class SentMessageArchive
{
    private readonly ArchiveDatabase database;
    private readonly ArchiveAccountStore? accounts;
    private readonly Pop3ConnectionSettings? options;
    private readonly ArchiveChangeNotifier notifier;

    internal SentMessageArchive(
        ArchiveDatabase database,
        ArchiveAccountStore accounts,
        ArchiveChangeNotifier notifier)
    {
        this.database = database;
        this.accounts = accounts;
        this.notifier = notifier;
    }

    internal SentMessageArchive(
        ArchiveDatabase database,
        Pop3ConnectionSettings options,
        ArchiveChangeNotifier notifier)
    {
        this.database = database;
        this.options = options;
        this.notifier = notifier;
    }

    public long? Save(byte[] mime, CancellationToken cancellationToken)
    {
        if (this.accounts is not null)
        {
            var account = this.accounts.GetOutgoingAccount();
            return account is null ? null : this.SaveForAccount(account.Id, mime, cancellationToken);
        }

        if (this.options is null || !this.options.IsConfigured || string.IsNullOrWhiteSpace(this.options.UserName))
        {
            return null;
        }

        var mailboxKey = Pop3FileArchive.ComputeMailboxKey(this.options);
        long accountId;
        using (var connection = this.database.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO accounts (display_name, account_type, pop3_mailbox_key)
                VALUES ($name, 'pop3', $key)
                ON CONFLICT (pop3_mailbox_key) DO NOTHING;
                SELECT id FROM accounts WHERE pop3_mailbox_key = $key;
                """;
            command.Parameters.AddWithValue("$name", this.options.UserName);
            command.Parameters.AddWithValue("$key", mailboxKey);
            accountId = (long)command.ExecuteScalar()!;
        }

        return this.SaveForAccount(accountId, mime, cancellationToken);
    }

    private long? SaveForAccount(long accountId, byte[] mime, CancellationToken cancellationToken)
    {
        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        long? sentFolderId;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT id FROM archive_folders WHERE folder_type = $sent;";
            command.Parameters.AddWithValue("$sent", (int)FolderType.Sent);
            sentFolderId = (long?)command.ExecuteScalar();
        }

        if (sentFolderId is null) return null;

        var writer = new ArchiveMessageWriter(connection, accountId);
        var (messageId, isNew, _) = writer.GetOrAdd(
            mime,
            transaction,
            cancellationToken,
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            sentFolderId);
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        if (isNew)
        {
            this.notifier.NotifyMessagesChanged();
        }

        return messageId;
    }
}
