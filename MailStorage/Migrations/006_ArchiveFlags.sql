CREATE TABLE archive_flags (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL COLLATE NOCASE UNIQUE
);

INSERT OR IGNORE INTO archive_flags (name)
SELECT flag_name FROM mbox_sources
UNION
SELECT flag_name FROM message_flag_assignments;

ALTER TABLE mbox_sources ADD COLUMN flag_id INTEGER REFERENCES archive_flags(id) ON DELETE SET NULL;

UPDATE mbox_sources
SET flag_id = (SELECT id FROM archive_flags WHERE name = mbox_sources.flag_name);

CREATE INDEX mbox_sources_flag ON mbox_sources (flag_id);

DROP VIEW message_flags;
ALTER TABLE message_flag_assignments RENAME TO old_message_flag_assignments;

CREATE TABLE message_flag_assignments (
    account_id INTEGER NOT NULL,
    message_id INTEGER NOT NULL,
    flag_id INTEGER NOT NULL REFERENCES archive_flags(id) ON DELETE CASCADE,
    PRIMARY KEY (account_id, message_id, flag_id),
    FOREIGN KEY (account_id, message_id) REFERENCES messages(account_id, id) ON DELETE CASCADE
);

INSERT OR IGNORE INTO message_flag_assignments (account_id, message_id, flag_id)
SELECT old.account_id, old.message_id, flag.id
FROM old_message_flag_assignments AS old
JOIN archive_flags AS flag ON flag.name = old.flag_name;

DROP TABLE old_message_flag_assignments;
CREATE INDEX message_flag_assignments_flag ON message_flag_assignments (flag_id, account_id, message_id);

CREATE VIEW message_flags AS
SELECT link.account_id, link.message_id, flag.name AS flag_name, flag.id AS flag_id
FROM message_mbox_sources AS link
JOIN mbox_sources AS source ON source.account_id = link.account_id AND source.id = link.mbox_source_id
JOIN archive_flags AS flag ON flag.id = source.flag_id
UNION
SELECT entry.account_id, entry.message_id, flag.name, flag.id
FROM message_flag_assignments AS entry
JOIN archive_flags AS flag ON flag.id = entry.flag_id;

PRAGMA user_version = 6;
