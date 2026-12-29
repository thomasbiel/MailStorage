ALTER TABLE archive_flags ADD COLUMN sort_position INTEGER NOT NULL DEFAULT 0;
PRAGMA user_version = 7;
