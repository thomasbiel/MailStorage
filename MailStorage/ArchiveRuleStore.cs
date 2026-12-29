using Microsoft.Data.Sqlite;

namespace MailStorage;

internal sealed class ArchiveRuleStore(ArchiveDatabase database)
{
    private const string RuleSelect = """
        SELECT r.id, r.name, r.account_id, r.flag_id, f.name, r.is_enabled, r.target_trash, r.mark_as_read,
               c.field, c.operator, c.value
        FROM flag_rules AS r
        LEFT JOIN archive_flags AS f ON f.id = r.flag_id
        LEFT JOIN flag_rule_conditions AS c ON c.rule_id = r.id
        """;

    private readonly ArchiveDatabase database = database;

    public IReadOnlyList<FlagRule> GetAll()
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = RuleSelect + " ORDER BY r.id, c.sort_order;";
        return ReadRules(command);
    }

    public (FlagRuleSaveStatus Status, FlagRule? Rule) Create(FlagRuleInput input)
    {
        if (FlagRuleValidator.Validate(input) is not { } rule)
        {
            return (FlagRuleSaveStatus.Invalid, null);
        }

        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        if (!ReferencesExist(connection, transaction, rule))
        {
            return (FlagRuleSaveStatus.Invalid, null);
        }

        long id;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO flag_rules (name, account_id, flag_id, is_enabled, target_trash, mark_as_read)
                VALUES ($name, $account, $flag, $enabled, $trash, $read)
                RETURNING id;
                """;

            command.Parameters.AddWithValue("$name", rule.Name);
            command.Parameters.AddWithValue("$account", (object?)rule.AccountId ?? DBNull.Value);
            command.Parameters.AddWithValue("$flag", (object?)rule.TargetFlagId ?? DBNull.Value);
            command.Parameters.AddWithValue("$enabled", rule.IsEnabled);
            command.Parameters.AddWithValue("$trash", rule.TargetTrash);
            command.Parameters.AddWithValue("$read", rule.MarkAsRead);
            id = (long)command.ExecuteScalar()!;
        }

        InsertConditions(connection, transaction, id, rule.Conditions);
        var saved = ReadRule(connection, transaction, id)!;
        transaction.Commit();
        return (FlagRuleSaveStatus.Saved, saved);
    }

    public (FlagRuleSaveStatus Status, FlagRule? Rule) Update(long id, FlagRuleInput input)
    {
        if (FlagRuleValidator.Validate(input) is not { } rule)
        {
            return (FlagRuleSaveStatus.Invalid, null);
        }

        using var connection = this.database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT EXISTS (SELECT 1 FROM flag_rules WHERE id = $id);";
            command.Parameters.AddWithValue("$id", id);
            if ((long)command.ExecuteScalar()! == 0)
            {
                return (FlagRuleSaveStatus.NotFound, null);
            }
        }

        if (!ReferencesExist(connection, transaction, rule))
        {
            return (FlagRuleSaveStatus.Invalid, null);
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE flag_rules
                SET name = $name, account_id = $account, flag_id = $flag, is_enabled = $enabled,
                    target_trash = $trash, mark_as_read = $read
                WHERE id = $id;
                DELETE FROM flag_rule_conditions WHERE rule_id = $id;
                """;

            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$name", rule.Name);
            command.Parameters.AddWithValue("$account", (object?)rule.AccountId ?? DBNull.Value);
            command.Parameters.AddWithValue("$flag", (object?)rule.TargetFlagId ?? DBNull.Value);
            command.Parameters.AddWithValue("$enabled", rule.IsEnabled);
            command.Parameters.AddWithValue("$trash", rule.TargetTrash);
            command.Parameters.AddWithValue("$read", rule.MarkAsRead);
            command.ExecuteNonQuery();
        }

        InsertConditions(connection, transaction, id, rule.Conditions);
        var saved = ReadRule(connection, transaction, id)!;
        transaction.Commit();
        return (FlagRuleSaveStatus.Saved, saved);
    }

    public bool Delete(long id)
    {
        using var connection = this.database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM flag_rules WHERE id = $id;";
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

        using var action = CreateActionCommand(connection, transaction, rule);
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
        FlagRule rule)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$message", 0L);
        if (rule.TargetFlagId is { } flag)
        {
            command.CommandText = """
                INSERT INTO message_flag_assignments (account_id, message_id, flag_id)
                SELECT account_id, id, $flag FROM messages WHERE id = $message
                ON CONFLICT (account_id, message_id, flag_id) DO NOTHING;
                """;

            command.Parameters.AddWithValue("$flag", flag);
        }
        else if (rule.TargetTrash)
        {
            command.CommandText = """
                INSERT INTO message_trash (message_id) VALUES ($message)
                ON CONFLICT (message_id) DO NOTHING;
                """;
        }

        if (rule.MarkAsRead)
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
        FlagRule rule,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT m.id, m.subject, m.sender, m.recipients
            FROM messages AS m
            WHERE ($account IS NULL OR m.account_id = $account)
              AND NOT EXISTS (SELECT 1 FROM message_trash AS t WHERE t.message_id = m.id)
              AND ($trash = 1
                OR ($flag IS NOT NULL AND m.id NOT IN (SELECT message_id FROM message_flags WHERE flag_id = $flag))
                OR ($read = 1 AND NOT EXISTS (SELECT 1 FROM message_reads AS r WHERE r.message_id = m.id)));
            """;

        command.Parameters.AddWithValue("$account", (object?)rule.AccountId ?? DBNull.Value);
        command.Parameters.AddWithValue("$flag", (object?)rule.TargetFlagId ?? DBNull.Value);
        command.Parameters.AddWithValue("$trash", rule.TargetTrash);
        command.Parameters.AddWithValue("$read", rule.MarkAsRead);
        using var rows = command.ExecuteReader();
        var matches = new List<long>();
        while (rows.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FlagRuleMatcher.MatchesStored(
                rule,
                rows.GetString(1),
                rows.GetString(2),
                rows.GetString(3)))
            {
                matches.Add(rows.GetInt64(0));
            }
        }

        return matches;
    }

    internal static IReadOnlyList<FlagRule> LoadActive(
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
        ValidatedFlagRule rule)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT ($flag IS NULL OR EXISTS (SELECT 1 FROM archive_flags WHERE id = $flag AND name <> $inbox))
               AND ($account IS NULL OR EXISTS (SELECT 1 FROM accounts WHERE id = $account));
            """;

        command.Parameters.AddWithValue("$flag", (object?)rule.TargetFlagId ?? DBNull.Value);
        command.Parameters.AddWithValue("$inbox", ArchiveFlagName.Inbox);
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
            INSERT INTO flag_rule_conditions (rule_id, sort_order, field, operator, value)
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

    private static FlagRule? ReadRule(SqliteConnection connection, SqliteTransaction transaction, long id)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = RuleSelect + " WHERE r.id = $id ORDER BY r.id, c.sort_order;";
        command.Parameters.AddWithValue("$id", id);
        return ReadRules(command).SingleOrDefault();
    }

    private static IReadOnlyList<FlagRule> ReadRules(SqliteCommand command)
    {
        using var rows = command.ExecuteReader();
        var entries = new List<(FlagRule Rule, List<RuleCondition> Conditions)>();
        while (rows.Read())
        {
            var id = rows.GetInt64(0);
            if (entries.Count == 0 || entries[^1].Rule.Id != id)
            {
                var targetTrash = rows.GetBoolean(6);
                entries.Add((new FlagRule(
                    id,
                    rows.GetString(1),
                    rows.IsDBNull(2) ? null : rows.GetInt64(2),
                    rows.IsDBNull(3) ? null : rows.GetInt64(3),
                    targetTrash ? ArchiveFlagName.Trash : rows.IsDBNull(4) ? null : rows.GetString(4),
                    rows.GetBoolean(5),
                    [],
                    targetTrash,
                    rows.GetBoolean(7)), []));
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
