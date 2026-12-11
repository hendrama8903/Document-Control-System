-- Email Notification per user (2026-12-08): 0 = DMS sends this user no email. In-app
-- notifications are not affected. Set by an administrator in User Management; whether a type of
-- notification is emailed at all stays in Notification Settings (TB_M_NOTIFICATION_SETTING).
-- Run before deploying the application. Safe to run again.
IF COL_LENGTH('dbo.TB_M_USER', 'EMAIL_ENABLED') IS NULL
    ALTER TABLE dbo.TB_M_USER ADD EMAIL_ENABLED BIT NOT NULL
        CONSTRAINT DF_TB_M_USER_EMAIL_ENABLED DEFAULT (1);
GO
