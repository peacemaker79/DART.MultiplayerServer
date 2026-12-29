-- NDE multiplayer board ownership and replay protection
-- Review the existing table engines and column types before applying.
-- This migration intentionally does not add a foreign key until the
-- accounts/boards storage engines and account key types are confirmed.

ALTER TABLE boards
    ADD COLUMN account_id INT NULL,
    ADD COLUMN registered_at DATETIME NULL,
    ADD COLUMN multiplayer_enabled TINYINT(1) NOT NULL DEFAULT 0,
    ADD INDEX idx_boards_account_id (account_id);

CREATE TABLE multiplayer_api_nonces (
    id BIGINT UNSIGNED NOT NULL AUTO_INCREMENT,
    nonce VARCHAR(128) NOT NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (id),
    UNIQUE KEY uq_multiplayer_nonce (nonce),
    KEY idx_multiplayer_nonce_created (created_at)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- Optional cleanup, run periodically:
-- DELETE FROM multiplayer_api_nonces
-- WHERE created_at < UTC_TIMESTAMP() - INTERVAL 1 DAY;
