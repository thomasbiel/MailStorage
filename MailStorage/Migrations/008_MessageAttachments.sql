CREATE TABLE message_attachment_index (
    message_id INTEGER PRIMARY KEY REFERENCES message_raw(message_id) ON DELETE CASCADE
);

CREATE TABLE message_attachments (
    message_id INTEGER NOT NULL REFERENCES message_attachment_index(message_id) ON DELETE CASCADE,
    attachment_id INTEGER NOT NULL CHECK (attachment_id > 0),
    file_name TEXT NOT NULL,
    PRIMARY KEY (message_id, attachment_id)
);

PRAGMA user_version = 8;
