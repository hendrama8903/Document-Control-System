-- New User redesign (2026-11-26): a temporary password set by an administrator must be
-- changed at the first login. Existing users are not affected (default 0).
IF COL_LENGTH('dbo.TB_M_USER', 'MUST_CHANGE_PASSWORD') IS NULL
BEGIN
    ALTER TABLE dbo.TB_M_USER ADD MUST_CHANGE_PASSWORD BIT NOT NULL
        CONSTRAINT DF_TB_M_USER_MUST_CHANGE_PASSWORD DEFAULT (0);
END
GO
