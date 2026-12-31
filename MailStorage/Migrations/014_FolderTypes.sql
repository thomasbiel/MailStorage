-- Persisted FolderType values: Custom = 0, Inbox = 1, Sent = 2, Trash = 3.
ALTER TABLE archive_folders ADD COLUMN folder_type INTEGER NOT NULL DEFAULT 0 CHECK (folder_type IN (0, 1, 2, 3));

-- Identify the original system rows once while upgrading schema version 13.
UPDATE archive_folders SET folder_type = 1 WHERE name = 'Inbox';
UPDATE archive_folders SET folder_type = 3 WHERE name = 'Papierkorb';
INSERT INTO archive_folders (name, sort_position, folder_type)
SELECT 'Gesendet', COALESCE(MAX(sort_position), 0) + 1, 2 FROM archive_folders WHERE 1
ON CONFLICT (name) DO UPDATE SET folder_type = excluded.folder_type;
CREATE UNIQUE INDEX archive_folders_folder_type ON archive_folders (folder_type) WHERE folder_type <> 0;

DROP TRIGGER messages_folder_default;
CREATE TRIGGER messages_folder_default AFTER INSERT ON messages WHEN new.folder_id IS NULL BEGIN
    UPDATE messages SET folder_id = (SELECT id FROM archive_folders WHERE folder_type = 1) WHERE id = new.id;
END;

DROP TRIGGER system_folders_keep_name;
DROP TRIGGER system_folders_keep_row;

CREATE TRIGGER system_folders_keep_identity BEFORE UPDATE OF id, folder_type ON archive_folders
WHEN old.folder_type IS NOT new.folder_type OR (old.folder_type <> 0 AND old.id <> new.id) BEGIN
    SELECT RAISE(ABORT, 'System folder identity cannot be changed');
END;

CREATE TRIGGER system_folders_keep_row BEFORE DELETE ON archive_folders
WHEN old.folder_type <> 0 BEGIN
    SELECT RAISE(ABORT, 'System folders cannot be removed');
END;

PRAGMA user_version = 14;
