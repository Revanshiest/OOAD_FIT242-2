CREATE TABLE IF NOT EXISTS player_accounts (
    player_id TEXT PRIMARY KEY,
    email TEXT NOT NULL UNIQUE,
    password_salt BLOB NOT NULL,
    password_hash BLOB NOT NULL,
    password_iterations INTEGER NOT NULL,
    created_at_utc TEXT NOT NULL,
    status INTEGER NOT NULL
);

CREATE TABLE IF NOT EXISTS verification_challenges (
    challenge_id TEXT PRIMARY KEY,
    flow_type INTEGER NOT NULL,
    player_id TEXT NOT NULL,
    email TEXT NOT NULL,
    password_salt BLOB NOT NULL,
    password_hash BLOB NOT NULL,
    password_iterations INTEGER NOT NULL,
    code_hash BLOB NOT NULL,
    created_at_utc TEXT NOT NULL,
    expires_at_utc TEXT NOT NULL,
    failed_attempts INTEGER NOT NULL,
    maximum_attempts INTEGER NOT NULL,
    status INTEGER NOT NULL
);

CREATE INDEX IF NOT EXISTS ix_verification_challenges_player_id_created
    ON verification_challenges (player_id, created_at_utc DESC);

CREATE INDEX IF NOT EXISTS ix_verification_challenges_email_created
    ON verification_challenges (email, created_at_utc DESC);

CREATE TABLE IF NOT EXISTS player_sessions (
    session_id TEXT PRIMARY KEY,
    player_id TEXT NOT NULL,
    token_hash BLOB NOT NULL,
    issued_at_utc TEXT NOT NULL,
    expires_at_utc TEXT NOT NULL,
    status INTEGER NOT NULL
);

CREATE UNIQUE INDEX IF NOT EXISTS ix_player_sessions_token_hash
    ON player_sessions (token_hash);

CREATE TABLE IF NOT EXISTS lobby_entries (
    session_id TEXT PRIMARY KEY,
    player_id TEXT NOT NULL,
    entered_at_utc TEXT NOT NULL,
    session_expires_at_utc TEXT NOT NULL
);
