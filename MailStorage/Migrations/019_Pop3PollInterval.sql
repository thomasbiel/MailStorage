ALTER TABLE accounts ADD COLUMN pop3_poll_interval_minutes INTEGER
    CHECK (pop3_poll_interval_minutes BETWEEN 1 AND 2147483647);

UPDATE accounts SET pop3_poll_interval_minutes = 15 WHERE account_type = 'pop3';

PRAGMA user_version = 19;
