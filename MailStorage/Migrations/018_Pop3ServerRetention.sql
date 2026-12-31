ALTER TABLE accounts ADD COLUMN pop3_retention_months INTEGER
    CHECK (pop3_retention_months BETWEEN 1 AND 1200);

UPDATE accounts SET pop3_retention_months = 3 WHERE account_type = 'pop3';

PRAGMA user_version = 18;
