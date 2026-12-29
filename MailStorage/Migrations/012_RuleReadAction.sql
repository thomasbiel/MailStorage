ALTER TABLE flag_rules ADD COLUMN mark_as_read INTEGER NOT NULL DEFAULT 0 CHECK (mark_as_read IN (0, 1));
ALTER TABLE flag_rules ADD COLUMN target_trash INTEGER NOT NULL DEFAULT 0 CHECK (target_trash IN (0, 1));

UPDATE flag_rules SET target_trash = 1 WHERE flag_id IS NULL;

PRAGMA user_version = 12;
