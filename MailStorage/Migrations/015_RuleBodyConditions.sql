ALTER TABLE mail_rule_conditions RENAME TO previous_mail_rule_conditions;

CREATE TABLE mail_rule_conditions (
    rule_id INTEGER NOT NULL REFERENCES mail_rules(id) ON DELETE CASCADE,
    sort_order INTEGER NOT NULL,
    field TEXT NOT NULL CHECK (field IN ('sender', 'recipient', 'subject', 'body')),
    operator TEXT NOT NULL CHECK (operator IN ('addressOrDomain', 'contains', 'startsWith')),
    value TEXT NOT NULL,
    PRIMARY KEY (rule_id, sort_order)
);

INSERT INTO mail_rule_conditions (rule_id, sort_order, field, operator, value)
SELECT rule_id, sort_order, field, operator, value FROM previous_mail_rule_conditions;

DROP TABLE previous_mail_rule_conditions;

PRAGMA user_version = 15;
