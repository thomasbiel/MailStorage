CREATE TABLE flag_rules (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    account_id INTEGER REFERENCES accounts(id) ON DELETE CASCADE,
    flag_id INTEGER NOT NULL REFERENCES archive_flags(id) ON DELETE CASCADE,
    is_enabled INTEGER NOT NULL DEFAULT 1 CHECK (is_enabled IN (0, 1))
);

CREATE INDEX flag_rules_account ON flag_rules (account_id);
CREATE INDEX flag_rules_flag ON flag_rules (flag_id);

CREATE TABLE flag_rule_conditions (
    rule_id INTEGER NOT NULL REFERENCES flag_rules(id) ON DELETE CASCADE,
    sort_order INTEGER NOT NULL,
    field TEXT NOT NULL CHECK (field IN ('sender', 'recipient', 'subject')),
    operator TEXT NOT NULL CHECK (operator IN ('addressOrDomain', 'contains', 'startsWith')),
    value TEXT NOT NULL,
    PRIMARY KEY (rule_id, sort_order)
);

PRAGMA user_version = 10;
