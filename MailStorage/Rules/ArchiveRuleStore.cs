using Microsoft.Data.Sqlite;

namespace MailStorage;

internal sealed class ArchiveRuleStore(ArchiveDatabase database)
{
    private const string RuleSelect = """
        SELECT r.id, r.name, r.account_id, r.folder_id, f.name, r.is_enabled, r.mark_as_read, f.folder_type,
               c.field, c.operator, c.value
        FROM mail_rules AS r
        LEFT JOIN archive_folders AS f ON f.id = r.folder_id
        LEFT JOIN mail_rule_conditions AS c ON c.rule_id = r.id
        """;

    private readonly ArchiveDatabase database = database;

    public IReadOnlyList<MailRule> GetAll()
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = RuleSelect + " ORDER BY r.id, c.sort_order;";
        return ReadRules(command);
    }

    public (MailRuleSaveStatus Status, MailRule? Rule) Create(MailRuleInput input)
    {
        if (MailRuleValidator.Validate(input) is not { } rule)
        {
            return (MailRuleSaveStatus.Invalid, null);
        }

        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        if (!ReferencesExist(connection, transaction, rule))
        {
            return (MailRuleSaveStatus.Invalid, null);
        }

        long id;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO mail_rules (name, account_id, folder_id, is_enabled, mark_as_read)
                VALUES ($name, $account, $folder, $enabled, $read)
                RETURNING id;
                """;

            command.Parameters.AddWithValue("$name", rule.Name);
            command.Parameters.AddWithValue("$account", (object?)rule.AccountId ?? DBNull.Value);
            command.Parameters.AddWithValue("$folder", (object?)rule.TargetFolderId ?? DBNull.Value);
            command.Parameters.AddWithValue("$enabled", rule.IsEnabled);
            command.Parameters.AddWithValue("$read", rule.MarkAsRead);
            id = (long)command.ExecuteScalar()!;
        }

        InsertConditions(connection, transaction, id, rule.Conditions);
        var saved = ReadRule(connection, transaction, id)!;
        transaction.Commit();
        return (MailRuleSaveStatus.Saved, saved);
    }

    public (MailRuleSaveStatus Status, MailRule? Rule) Update(long id, MailRuleInput input)
    {
        if (MailRuleValidator.Validate(input) is not { } rule)
        {
            return (MailRuleSaveStatus.Invalid, null);
        }

        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT EXISTS (SELECT 1 FROM mail_rules WHERE id = $id);";
            command.Parameters.AddWithValue("$id", id);
            if ((long)command.ExecuteScalar()! == 0)
            {
                return (MailRuleSaveStatus.NotFound, null);
            }
        }

        if (!ReferencesExist(connection, transaction, rule))
        {
            return (MailRuleSaveStatus.Invalid, null);
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE mail_rules
                SET name = $name, account_id = $account, folder_id = $folder, is_enabled = $enabled,
                    mark_as_read = $read
                WHERE id = $id;
                DELETE FROM mail_rule_conditions WHERE rule_id = $id;
                """;

            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$name", rule.Name);
            command.Parameters.AddWithValue("$account", (object?)rule.AccountId ?? DBNull.Value);
            command.Parameters.AddWithValue("$folder", (object?)rule.TargetFolderId ?? DBNull.Value);
            command.Parameters.AddWithValue("$enabled", rule.IsEnabled);
            command.Parameters.AddWithValue("$read", rule.MarkAsRead);
            command.ExecuteNonQuery();
        }

        InsertConditions(connection, transaction, id, rule.Conditions);
        var saved = ReadRule(connection, transaction, id)!;
        transaction.Commit();
        return (MailRuleSaveStatus.Saved, saved);
    }

    public bool Delete(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM mail_rules WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    public int? Execute(long id, CancellationToken cancellationToken)
    {
        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var rule = ReadRule(connection, transaction, id);
        if (rule is null) return null;

        var matches = FindMatches(
            connection,
            transaction,
            rule,
            cancellationToken);

        using var action = CreateActionCommand(
            connection,
            transaction,
            rule.TargetFolderId,
            rule.MarkAsRead);
        var message = action.Parameters["$message"];
        var appliedCount = 0;
        foreach (var messageId in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            message.Value = messageId;
            if (action.ExecuteNonQuery() > 0)
            {
                appliedCount++;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return appliedCount;
    }

    internal static SqliteCommand CreateActionCommand(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long? targetFolderId,
        bool markAsRead)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$message", 0L);
        if (targetFolderId is { } folder)
        {
            command.CommandText = """
                UPDATE messages SET folder_id = $folder
                WHERE id = $message AND folder_id <> $folder;
                """;

            command.Parameters.AddWithValue("$folder", folder);
        }

        if (markAsRead)
        {
            command.CommandText += "\n" + """
                INSERT INTO message_reads (message_id) VALUES ($message)
                ON CONFLICT (message_id) DO NOTHING;
                """;
        }

        return command;
    }

    private static IReadOnlyList<long> FindMatches(
        SqliteConnection connection,
        SqliteTransaction transaction,
        MailRule rule,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT m.id, m.subject, m.sender, m.recipients, CASE WHEN $matchBody THEN m.body_text ELSE '' END
            FROM messages AS m
            WHERE ($account IS NULL OR m.account_id = $account)
              AND m.folder_id <> (SELECT id FROM archive_folders WHERE folder_type = $trash)
              AND (m.folder_id <> $folder
                OR ($read = 1 AND NOT EXISTS (SELECT 1 FROM message_reads AS r WHERE r.message_id = m.id)));
            """;

        command.Parameters.AddWithValue("$account", (object?)rule.AccountId ?? DBNull.Value);
        command.Parameters.AddWithValue("$folder", (object?)rule.TargetFolderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$trash", (int)FolderType.Trash);
        command.Parameters.AddWithValue("$read", rule.MarkAsRead);
        command.Parameters.AddWithValue("$matchBody", rule.Conditions.Any(condition => condition.Field == RuleField.Body));
        var matchSender = rule.Conditions.Any(condition => condition.Field == RuleField.Sender);
        var matchRecipient = rule.Conditions.Any(condition => condition.Field == RuleField.Recipient);
        using var rows = command.ExecuteReader();
        var matches = new List<long>();
        while (rows.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = new MessageRuleSource(
                rows.GetString(1),
                matchSender ? MailMetadata.ReadAddresses(rows.GetString(2)) : [],
                matchRecipient ? MailMetadata.ReadAddresses(rows.GetString(3)) : [],
                rows.GetString(4));

            if (MailRuleMatcher.MatchesStored(rule, source))
            {
                matches.Add(rows.GetInt64(0));
            }
        }

        return matches;
    }

    internal static IReadOnlyList<MailRule> LoadActive(
        SqliteConnection connection,
        long accountId,
        SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = RuleSelect + """
             WHERE r.is_enabled = 1 AND (r.account_id IS NULL OR r.account_id = $account)
             ORDER BY r.id, c.sort_order;
            """;

        command.Parameters.AddWithValue("$account", accountId);
        return ReadRules(command);
    }

    private static bool ReferencesExist(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ValidatedMailRule rule)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT ($folder IS NULL OR EXISTS (SELECT 1 FROM archive_folders WHERE id = $folder))
               AND ($account IS NULL OR EXISTS (SELECT 1 FROM accounts WHERE id = $account));
            """;

        command.Parameters.AddWithValue("$folder", (object?)rule.TargetFolderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$account", (object?)rule.AccountId ?? DBNull.Value);
        return (long)command.ExecuteScalar()! != 0;
    }

    private static void InsertConditions(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long ruleId,
        IReadOnlyList<RuleCondition> conditions)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO mail_rule_conditions (rule_id, sort_order, field, operator, value)
            VALUES ($rule, $order, $field, $operator, $value);
            """;

        command.Parameters.AddWithValue("$rule", ruleId);
        var order = command.Parameters.AddWithValue("$order", 0);
        var field = command.Parameters.AddWithValue("$field", string.Empty);
        var ruleOperator = command.Parameters.AddWithValue("$operator", string.Empty);
        var value = command.Parameters.AddWithValue("$value", string.Empty);
        for (var index = 0; index < conditions.Count; index++)
        {
            var condition = conditions[index];
            order.Value = index;
            field.Value = FieldText(condition.Field);
            ruleOperator.Value = OperatorText(condition.Operator);
            value.Value = condition.Value;
            command.ExecuteNonQuery();
        }
    }

    private static MailRule? ReadRule(SqliteConnection connection, SqliteTransaction transaction, long id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = RuleSelect + " WHERE r.id = $id ORDER BY r.id, c.sort_order;";
        command.Parameters.AddWithValue("$id", id);
        return ReadRules(command).SingleOrDefault();
    }

    private static IReadOnlyList<MailRule> ReadRules(SqliteCommand command)
    {
        using var rows = command.ExecuteReader();
        var entries = new List<(MailRule Rule, List<RuleCondition> Conditions)>();
        while (rows.Read())
        {
            var id = rows.GetInt64(0);
            if (entries.Count == 0 || entries[^1].Rule.Id != id)
            {
                entries.Add((new MailRule(
                    id,
                    rows.GetString(1),
                    rows.IsDBNull(2) ? null : rows.GetInt64(2),
                    rows.IsDBNull(3) ? null : rows.GetInt64(3),
                    rows.IsDBNull(4) ? null : rows.GetString(4),
                    rows.GetBoolean(5),
                    [],
                    rows.GetBoolean(6),
                    rows.IsDBNull(7) ? null : (FolderType)rows.GetInt32(7)), []));
            }

            if (!rows.IsDBNull(8))
            {
                entries[^1].Conditions.Add(new RuleCondition(
                    ParseField(rows.GetString(8)),
                    ParseOperator(rows.GetString(9)),
                    rows.GetString(10)));
            }
        }

        return entries.Select(entry => entry.Rule with { Conditions = entry.Conditions }).ToArray();
    }

    private static string FieldText(RuleField field)
    {
        return field switch
        {
            RuleField.Sender => "sender",
            RuleField.Recipient => "recipient",
            RuleField.Subject => "subject",
            RuleField.Body => "body",
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, null)
        };
    }

    private static string OperatorText(RuleOperator ruleOperator)
    {
        return ruleOperator switch
        {
            RuleOperator.AddressOrDomain => "addressOrDomain",
            RuleOperator.Contains => "contains",
            RuleOperator.StartsWith => "startsWith",
            _ => throw new ArgumentOutOfRangeException(nameof(ruleOperator), ruleOperator, null)
        };
    }

    private static RuleField ParseField(string text)
    {
        return Enum.TryParse<RuleField>(text, ignoreCase: true, out var field)
            ? field
            : throw new InvalidOperationException($"Unknown rule field '{text}'.");
    }

    private static RuleOperator ParseOperator(string text)
    {
        return Enum.TryParse<RuleOperator>(text, ignoreCase: true, out var ruleOperator)
            ? ruleOperator
            : throw new InvalidOperationException($"Unknown rule operator '{text}'.");
    }
}
