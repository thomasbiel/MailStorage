CREATE TABLE message_trash (
    message_id INTEGER PRIMARY KEY REFERENCES messages(id) ON DELETE CASCADE
);

PRAGMA user_version = 5;
