DROP VIEW message_flags;
ALTER TABLE archive_flags RENAME TO archive_folders;
ALTER TABLE mbox_sources RENAME COLUMN flag_name TO folder_name;
ALTER TABLE mbox_sources RENAME COLUMN flag_id TO folder_id;
ALTER TABLE flag_rules RENAME TO mail_rules;
ALTER TABLE flag_rule_conditions RENAME TO mail_rule_conditions;
ALTER TABLE mail_rules RENAME COLUMN flag_id TO folder_id;

-- A Thunderbird import can already have a folder named Papierkorb.
UPDATE archive_folders
SET name = (
    WITH RECURSIVE available_name (number, candidate) AS (
        VALUES (1, 'Papierkorb (Import)')
        UNION ALL
        SELECT number + 1, 'Papierkorb (Import ' || (number + 1) || ')'
        FROM available_name
        WHERE EXISTS (SELECT 1 FROM archive_folders WHERE name = candidate)
    )
    SELECT candidate FROM available_name
    WHERE NOT EXISTS (SELECT 1 FROM archive_folders WHERE name = candidate)
)
WHERE name = 'Papierkorb';

INSERT INTO archive_folders (name, sort_position)
SELECT 'Papierkorb', MAX(sort_position) + 1 FROM archive_folders;

UPDATE mail_rules
SET folder_id = (SELECT id FROM archive_folders WHERE name = 'Papierkorb')
WHERE target_trash = 1;
ALTER TABLE mail_rules DROP COLUMN target_trash;

ALTER TABLE messages ADD COLUMN folder_id INTEGER REFERENCES archive_folders(id);

-- A move must not update the full-text index.
DROP TRIGGER messages_search_update;
CREATE TRIGGER messages_search_update AFTER UPDATE OF subject, sender, recipients, body_text ON messages BEGIN
    INSERT INTO message_search (message_search, rowid, subject, sender, recipients, body_text)
    VALUES ('delete', old.id, old.subject, old.sender, old.recipients, old.body_text);
    INSERT INTO message_search (rowid, subject, sender, recipients, body_text)
    VALUES (new.id, new.subject, new.sender, new.recipients, new.body_text);
END;

UPDATE messages
SET folder_id = CASE
    WHEN EXISTS (SELECT 1 FROM message_trash AS trash WHERE trash.message_id = messages.id)
        THEN (SELECT id FROM archive_folders WHERE name = 'Papierkorb')
    ELSE COALESCE(
        (SELECT a.flag_id FROM message_flag_assignments AS a
         WHERE a.account_id = messages.account_id AND a.message_id = messages.id
         ORDER BY a.rowid DESC LIMIT 1),
        (SELECT source.folder_id FROM message_mbox_sources AS link
         JOIN mbox_sources AS source ON source.id = link.mbox_source_id AND source.account_id = link.account_id
         WHERE link.account_id = messages.account_id AND link.message_id = messages.id
             AND source.folder_id IS NOT NULL
         ORDER BY source.id LIMIT 1),
        (SELECT id FROM archive_folders WHERE name = 'Inbox'))
    END;

CREATE INDEX messages_folder ON messages (folder_id);

CREATE TRIGGER messages_folder_default AFTER INSERT ON messages WHEN new.folder_id IS NULL BEGIN
    UPDATE messages SET folder_id = (SELECT id FROM archive_folders WHERE name = 'Inbox') WHERE id = new.id;
END;

CREATE TRIGGER messages_folder_required BEFORE UPDATE OF folder_id ON messages WHEN new.folder_id IS NULL BEGIN
    SELECT RAISE(ABORT, 'A message must belong to a folder');
END;

CREATE TRIGGER system_folders_keep_name BEFORE UPDATE OF name ON archive_folders
WHEN old.name IN ('Inbox', 'Papierkorb') AND new.name <> old.name COLLATE BINARY BEGIN
    SELECT RAISE(ABORT, 'System folders cannot be renamed');
END;

CREATE TRIGGER system_folders_keep_row BEFORE DELETE ON archive_folders
WHEN old.name IN ('Inbox', 'Papierkorb') BEGIN
    SELECT RAISE(ABORT, 'System folders cannot be removed');
END;

DROP TABLE message_trash;
DROP TABLE message_flag_assignments;

PRAGMA user_version = 13;
