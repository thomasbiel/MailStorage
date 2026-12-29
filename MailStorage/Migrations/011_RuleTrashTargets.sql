ALTER TABLE flag_rule_conditions RENAME TO previous_flag_rule_conditions;
ALTER TABLE flag_rules RENAME TO previous_flag_rules;

CREATE TABLE flag_rules (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    account_id INTEGER REFERENCES accounts(id) ON DELETE CASCADE,
    flag_id INTEGER REFERENCES archive_flags(id) ON DELETE CASCADE,
    is_enabled INTEGER NOT NULL DEFAULT 1 CHECK (is_enabled IN (0, 1))
);

CREATE TABLE flag_rule_conditions (
    rule_id INTEGER NOT NULL REFERENCES flag_rules(id) ON DELETE CASCADE,
    sort_order INTEGER NOT NULL,
    field TEXT NOT NULL CHECK (field IN ('sender', 'recipient', 'subject')),
    operator TEXT NOT NULL CHECK (operator IN ('addressOrDomain', 'contains', 'startsWith')),
    value TEXT NOT NULL,
    PRIMARY KEY (rule_id, sort_order)
);

INSERT INTO flag_rules (id, name, account_id, flag_id, is_enabled)
SELECT id, name, account_id, flag_id, is_enabled FROM previous_flag_rules;

INSERT INTO flag_rule_conditions (rule_id, sort_order, field, operator, value)
SELECT rule_id, sort_order, field, operator, value FROM previous_flag_rule_conditions;

DROP TABLE previous_flag_rule_conditions;
DROP TABLE previous_flag_rules;

CREATE INDEX flag_rules_account ON flag_rules (account_id);
CREATE INDEX flag_rules_flag ON flag_rules (flag_id);

PRAGMA user_version = 11;
