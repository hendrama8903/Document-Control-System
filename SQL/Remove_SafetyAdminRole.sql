-- =====================================================================
-- Removes the role SAFETY-ADMIN (2026-12-11, Hendra): it was made for the K3L secretariat, and the
-- DMS has QMS only (QmsOnly_Migration.sql). Its users become General User (USER); give them another
-- role in User Management when they need more. Safe to run again.
-- =====================================================================
SET XACT_ABORT ON;
BEGIN TRANSACTION;
UPDATE dbo.TB_M_USER SET ROLE_ID = 'USER', CHANGED_BY = 'dms.admin', CHANGED_DT = GETDATE() WHERE ROLE_ID = 'SAFETY-ADMIN';
DELETE FROM dbo.TB_M_AUTH_FUNCTION WHERE ROLE_ID = 'SAFETY-ADMIN';
DELETE FROM dbo.TB_M_AUTH_MENU     WHERE ROLE_ID = 'SAFETY-ADMIN';
DELETE FROM dbo.TB_M_ROLE          WHERE ROLE_ID = 'SAFETY-ADMIN';
COMMIT TRANSACTION;
GO
