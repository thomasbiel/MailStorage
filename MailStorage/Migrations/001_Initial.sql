CREATE TABLE accounts (
    id INTEGER PRIMARY KEY,
    display_name TEXT NOT NULL,
    account_type TEXT NOT NULL CHECK (account_type IN ('pop3', 'archive')),
    last_fetch_at TEXT,
    last_fetch_status TEXT
);

CREATE TABLE messages (
    id INTEGER PRIMARY KEY,
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    content_fingerprint BLOB NOT NULL CHECK (length(content_fingerprint) = 32),
    message_id_header TEXT,
    subject TEXT NOT NULL,
    sender TEXT NOT NULL,
    recipients TEXT NOT NULL,
    message_date TEXT,
    archived_at TEXT NOT NULL,
    body_text TEXT NOT NULL,
    UNIQUE (account_id, id),
    UNIQUE (account_id, content_fingerprint)
);

CREATE INDEX messages_account_date ON messages (account_id, message_date);

CREATE TABLE message_raw (
    message_id INTEGER PRIMARY KEY,
    account_id INTEGER NOT NULL,
    mime BLOB NOT NULL,
    FOREIGN KEY (account_id, message_id) REFERENCES messages(account_id, id) ON DELETE CASCADE
);

CREATE TABLE pop3_message_uids (
    account_id INTEGER NOT NULL,
    uidl TEXT NOT NULL,
    message_id INTEGER NOT NULL,
    PRIMARY KEY (account_id, uidl),
    FOREIGN KEY (account_id, message_id) REFERENCES messages(account_id, id) ON DELETE CASCADE
);

CREATE INDEX pop3_message_uids_message ON pop3_message_uids (account_id, message_id);

CREATE TABLE mbox_sources (
    id INTEGER PRIMARY KEY,
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    source_path TEXT NOT NULL,
    flag_name TEXT NOT NULL,
    UNIQUE (account_id, id),
    UNIQUE (account_id, source_path)
);

CREATE INDEX mbox_sources_account_flag ON mbox_sources (account_id, flag_name);

CREATE TABLE message_mbox_sources (
    account_id INTEGER NOT NULL,
    message_id INTEGER NOT NULL,
    mbox_source_id INTEGER NOT NULL,
    PRIMARY KEY (account_id, message_id, mbox_source_id),
    FOREIGN KEY (account_id, message_id) REFERENCES messages(account_id, id) ON DELETE CASCADE,
    FOREIGN KEY (account_id, mbox_source_id) REFERENCES mbox_sources(account_id, id) ON DELETE CASCADE
);

CREATE INDEX message_mbox_sources_source ON message_mbox_sources (account_id, mbox_source_id);

CREATE VIRTUAL TABLE message_search USING fts5 (
    subject,
    sender,
    recipients,
    body_text,
    content = 'messages',
    content_rowid = 'id'
);

CREATE TRIGGER messages_search_insert AFTER INSERT ON messages BEGIN
    INSERT INTO message_search (rowid, subject, sender, recipients, body_text)
    VALUES (new.id, new.subject, new.sender, new.recipients, new.body_text);
END;

CREATE TRIGGER messages_search_delete AFTER DELETE ON messages BEGIN
    INSERT INTO message_search (message_search, rowid, subject, sender, recipients, body_text)
    VALUES ('delete', old.id, old.subject, old.sender, old.recipients, old.body_text);
END;

CREATE TRIGGER messages_search_update AFTER UPDATE ON messages BEGIN
    INSERT INTO message_search (message_search, rowid, subject, sender, recipients, body_text)
    VALUES ('delete', old.id, old.subject, old.sender, old.recipients, old.body_text);
    INSERT INTO message_search (rowid, subject, sender, recipients, body_text)
    VALUES (new.id, new.subject, new.sender, new.recipients, new.body_text);
END;

CREATE TABLE tags (
    id INTEGER PRIMARY KEY,
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    name TEXT NOT NULL,
    UNIQUE (account_id, id),
    UNIQUE (account_id, name)
);

CREATE TABLE message_tags (
    account_id INTEGER NOT NULL,
    message_id INTEGER NOT NULL,
    tag_id INTEGER NOT NULL,
    PRIMARY KEY (account_id, message_id, tag_id),
    FOREIGN KEY (account_id, message_id) REFERENCES messages(account_id, id) ON DELETE CASCADE,
    FOREIGN KEY (account_id, tag_id) REFERENCES tags(account_id, id) ON DELETE CASCADE
);

CREATE INDEX message_tags_tag ON message_tags (account_id, tag_id);

CREATE TABLE address_books (
    id INTEGER PRIMARY KEY,
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    name TEXT NOT NULL,
    UNIQUE (account_id, id)
);

CREATE TABLE contacts (
    id INTEGER PRIMARY KEY,
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    display_name TEXT NOT NULL,
    email_address TEXT NOT NULL,
    UNIQUE (account_id, id)
);

CREATE TABLE address_book_contacts (
    account_id INTEGER NOT NULL,
    address_book_id INTEGER NOT NULL,
    contact_id INTEGER NOT NULL,
    PRIMARY KEY (account_id, address_book_id, contact_id),
    FOREIGN KEY (account_id, address_book_id) REFERENCES address_books(account_id, id) ON DELETE CASCADE,
    FOREIGN KEY (account_id, contact_id) REFERENCES contacts(account_id, id) ON DELETE CASCADE
);

CREATE INDEX address_book_contacts_contact ON address_book_contacts (account_id, contact_id);

CREATE TABLE mailing_lists (
    id INTEGER PRIMARY KEY,
    account_id INTEGER NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
    name TEXT NOT NULL,
    UNIQUE (account_id, id)
);

CREATE TABLE mailing_list_members (
    account_id INTEGER NOT NULL,
    mailing_list_id INTEGER NOT NULL,
    contact_id INTEGER NOT NULL,
    PRIMARY KEY (account_id, mailing_list_id, contact_id),
    FOREIGN KEY (account_id, mailing_list_id) REFERENCES mailing_lists(account_id, id) ON DELETE CASCADE,
    FOREIGN KEY (account_id, contact_id) REFERENCES contacts(account_id, id) ON DELETE CASCADE
);

CREATE INDEX mailing_list_members_contact ON mailing_list_members (account_id, contact_id);

PRAGMA user_version = 1;
