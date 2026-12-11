-- P4D rejection card (2026-12-09): who rejected a registration and when. CHANGED_BY/CHANGED_DT
-- could not be used, Update Location overwrites them. Run before deploying, then run
-- StoredProcedures\sp_P4DMaintenance_ApproveReject.sql. Safe to run again.
IF COL_LENGTH('dbo.TB_R_CTRL_DOCUMENT', 'REJECTED_BY') IS NULL
    ALTER TABLE dbo.TB_R_CTRL_DOCUMENT ADD REJECTED_BY VARCHAR(50) NULL;
GO
IF COL_LENGTH('dbo.TB_R_CTRL_DOCUMENT', 'REJECTED_DT') IS NULL
    ALTER TABLE dbo.TB_R_CTRL_DOCUMENT ADD REJECTED_DT DATETIME NULL;
GO
-- registrations rejected before this script: the last change is the best we have
UPDATE dbo.TB_R_CTRL_DOCUMENT
SET REJECTED_BY = CHANGED_BY, REJECTED_DT = CHANGED_DT
WHERE [STATUS] = '3' AND REJECTED_BY IS NULL;
GO
