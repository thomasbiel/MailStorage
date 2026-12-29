CREATE TABLE message_reads (
    message_id INTEGER PRIMARY KEY REFERENCES messages(id) ON DELETE CASCADE
);

PRAGMA user_version = 4;
