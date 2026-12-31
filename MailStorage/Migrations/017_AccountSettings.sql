ALTER TABLE accounts ADD COLUMN pop3_host TEXT;
ALTER TABLE accounts ADD COLUMN pop3_port INTEGER;
ALTER TABLE accounts ADD COLUMN pop3_socket_options TEXT;
ALTER TABLE accounts ADD COLUMN pop3_user_name TEXT;
ALTER TABLE accounts ADD COLUMN smtp_host TEXT;
ALTER TABLE accounts ADD COLUMN smtp_port INTEGER;
ALTER TABLE accounts ADD COLUMN smtp_socket_options TEXT;

PRAGMA user_version = 17;
