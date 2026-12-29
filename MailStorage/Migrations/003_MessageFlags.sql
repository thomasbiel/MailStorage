CREATE TABLE message_flag_assignments (
    account_id INTEGER NOT NULL,
    message_id INTEGER NOT NULL,
    flag_name TEXT NOT NULL,
    PRIMARY KEY (account_id, message_id, flag_name),
    FOREIGN KEY (account_id, message_id) REFERENCES messages(account_id, id) ON DELETE CASCADE
);

CREATE INDEX message_flag_assignments_flag ON message_flag_assignments (flag_name, account_id, message_id);

CREATE VIEW message_flags AS
SELECT link.account_id, link.message_id, source.flag_name
FROM message_mbox_sources AS link
JOIN mbox_sources AS source ON source.account_id = link.account_id AND source.id = link.mbox_source_id
UNION
SELECT account_id, message_id, flag_name
FROM message_flag_assignments;

PRAGMA user_version = 3;
