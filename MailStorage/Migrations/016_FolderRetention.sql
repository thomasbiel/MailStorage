ALTER TABLE archive_folders
ADD COLUMN retention_days INTEGER CHECK (retention_days IS NULL OR retention_days > 0);

UPDATE archive_folders SET retention_days = 90 WHERE folder_type = 3;

CREATE TABLE deleted_pop3_uids (
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    uidl TEXT NOT NULL,
    PRIMARY KEY (account_id, uidl)
);

PRAGMA user_version = 16;
