-- =============================================================================
-- GameTrack — лабораторная работа №5: роли и refresh-токены
-- 005_auth_roles_refresh_tokens.sql
--
-- Идемпотентная миграция существующей базы:
--   * добавляет accounts.role ('user' | 'admin');
--   * создаёт таблицу refresh_tokens, где хранится только SHA-256-хеш
--     непрозрачного refresh-токена;
--   * добавляет индексы для поиска активных токенов и очистки истёкших.
--
-- Запуск:
--   psql -h localhost -p 5432 -U postgres -d gametrack -v ON_ERROR_STOP=1 \
--        -f db/005_auth_roles_refresh_tokens.sql
-- =============================================================================

BEGIN;

-- -----------------------------------------------------------------------------
-- 1. Роль аккаунта.
-- -----------------------------------------------------------------------------
ALTER TABLE accounts
    ADD COLUMN IF NOT EXISTS role varchar(20) NOT NULL DEFAULT 'user';

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'accounts_role_check'
          AND conrelid = 'accounts'::regclass
    ) THEN
        ALTER TABLE accounts
            ADD CONSTRAINT accounts_role_check CHECK (role IN ('user', 'admin'));
    END IF;
END
$$;

-- -----------------------------------------------------------------------------
-- 2. Refresh-токены.
-- -----------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS refresh_tokens (
    id               bigint       NOT NULL GENERATED ALWAYS AS IDENTITY,
    account_id       bigint       NOT NULL,
    token_hash       char(64)     NOT NULL,
    created_at       timestamptz  NOT NULL DEFAULT now(),
    expires_at       timestamptz  NOT NULL,
    revoked_at       timestamptz,
    replaced_by_hash char(64),
    CONSTRAINT refresh_tokens_pkey        PRIMARY KEY (id),
    CONSTRAINT refresh_tokens_hash_key    UNIQUE (token_hash),
    CONSTRAINT refresh_tokens_account_fkey
        FOREIGN KEY (account_id) REFERENCES accounts (id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_refresh_tokens_account_active
    ON refresh_tokens (account_id)
    WHERE revoked_at IS NULL;

CREATE INDEX IF NOT EXISTS ix_refresh_tokens_expires_at
    ON refresh_tokens (expires_at);

COMMIT;
