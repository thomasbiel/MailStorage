INSERT INTO archive_flags (name, sort_position) VALUES ('Inbox', 0)
ON CONFLICT (name) DO UPDATE SET name = excluded.name;

ALTER TABLE accounts ADD COLUMN pop3_mailbox_key TEXT;
CREATE UNIQUE INDEX accounts_pop3_mailbox_key ON accounts (pop3_mailbox_key);

PRAGMA user_version = 9;
