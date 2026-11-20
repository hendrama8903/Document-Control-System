-- =====================================================================
-- Management System P3 (2026-11-20): every Document Category belongs to one management system.
-- QMS, K3L and ENV each have their own categories even at the same level, because their codes
-- (PDM / MN / PML), approval flows, templates and creators differ (SHE guidelines
-- SHE/ACU-SFH-01/004-005 for K3L, SHE/ACU-ENV-02/003-006 for ENV). A code may repeat across
-- systems (PRO in QMS, K3L and ENV); the number still differs: HMMI/PRO/K3L/001, HMMI/PRO/ENV/001.
--
--   * TB_M_DOCUMENT.MGMT_SYSTEM (NOT NULL, default QMS): the existing categories become QMS.
--   * The system EMS is renamed ENV: ENV (ISO 14001) is the active successor of EMS, as K3L is of
--     SMK3. It stays inactive until its secretariat and approval flows are set up.
--   * K3L and ENV categories per their guidelines (review cycle copied from the QMS category of
--     the same code / level, so their review reminders work the same).
-- Idempotent - safe to run again. Run on DMS_NEW after ManagementSystem_P2_Numbering_Migration.sql.
-- =====================================================================
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

-- 1. EMS -> ENV (no document or user carried EMS when this was written; moved anyway)
IF EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM WHERE MGMT_SYSTEM_CODE = 'EMS')
   AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM WHERE MGMT_SYSTEM_CODE = 'ENV')
BEGIN
	BEGIN TRAN;
	INSERT INTO dbo.TB_M_MGMT_SYSTEM (MGMT_SYSTEM_CODE, MGMT_SYSTEM_NAME, STANDARD_REF, NUMBER_CODE, SORT_NO, IS_ACTIVE,
		CREATED_BY, CREATED_DT, CHANGED_BY, CHANGED_DT, NUMBER_PATTERN_L1, NUMBER_PATTERN_L2, NUMBER_PATTERN_L3, NUMBER_PATTERN_L4)
	SELECT 'ENV', 'Environment', 'ISO 14001:2015', 'TMP_ENV', SORT_NO, IS_ACTIVE,
		CREATED_BY, CREATED_DT, 'dms.admin', GETDATE(), NUMBER_PATTERN_L1, NUMBER_PATTERN_L2, NUMBER_PATTERN_L3, NUMBER_PATTERN_L4
	FROM dbo.TB_M_MGMT_SYSTEM WHERE MGMT_SYSTEM_CODE = 'EMS';
	UPDATE dbo.TB_M_MGMT_SYSTEM_USER SET MGMT_SYSTEM_CODE = 'ENV' WHERE MGMT_SYSTEM_CODE = 'EMS';
	UPDATE dbo.TB_R_DOCUMENT SET MGMT_SYSTEM = 'ENV' WHERE MGMT_SYSTEM = 'EMS';
	UPDATE dbo.TB_R_DOCUMENT_HISTORY SET MGMT_SYSTEM = 'ENV' WHERE MGMT_SYSTEM = 'EMS';
	DELETE FROM dbo.TB_M_MGMT_SYSTEM WHERE MGMT_SYSTEM_CODE = 'EMS';
	UPDATE dbo.TB_M_MGMT_SYSTEM SET NUMBER_CODE = 'ENV' WHERE MGMT_SYSTEM_CODE = 'ENV';
	COMMIT;
END
GO
-- K3L / SMK3 names that say which is which
UPDATE dbo.TB_M_MGMT_SYSTEM SET MGMT_SYSTEM_NAME = 'K3L (Safety & Health)', STANDARD_REF = 'ISO 45001:2018, SMK3 PP 50/2012'
WHERE MGMT_SYSTEM_CODE = 'K3L' AND MGMT_SYSTEM_NAME = 'K3 & Lingkungan (Safety, Health, Environment)';
UPDATE dbo.TB_M_MGMT_SYSTEM SET MGMT_SYSTEM_NAME = 'SMK3 (archived, succeeded by K3L)'
WHERE MGMT_SYSTEM_CODE = 'SMK3' AND MGMT_SYSTEM_NAME = 'Sistem Manajemen K3';
GO

-- 2. The system of a category
IF COL_LENGTH('dbo.TB_M_DOCUMENT', 'MGMT_SYSTEM') IS NULL
	ALTER TABLE dbo.TB_M_DOCUMENT ADD MGMT_SYSTEM VARCHAR(10) NOT NULL
		CONSTRAINT DF_TB_M_DOCUMENT_MGMT_SYSTEM DEFAULT ('QMS') WITH VALUES;
GO

-- 3. K3L and ENV categories (only those not there yet)
INSERT INTO dbo.TB_M_DOCUMENT (DOCUMENT_CODE, DOCUMENT_NAME, LEVEL, DELETE_FLAG, REVIEW_CYCLE_MONTHS, MGMT_SYSTEM, CREATED_BY, CREATED_DT)
SELECT V.CODE, V.NAME, V.LVL, 0,
	(SELECT TOP 1 Q.REVIEW_CYCLE_MONTHS FROM dbo.TB_M_DOCUMENT Q
	 WHERE Q.MGMT_SYSTEM = 'QMS' AND ISNULL(Q.DELETE_FLAG, 0) = 0 AND Q.DOCUMENT_CODE = V.QMS_LIKE),
	V.SYS, 'dms.admin', GETDATE()
FROM (VALUES
	('K3L', 'MN',  'Manual K3L',                    1, 'PDM'),
	('K3L', 'PRO', 'Prosedur K3L',                  2, 'PRO'),
	('K3L', 'SOP', 'SOP K3L',                       3, 'SOP'),
	('K3L', 'IK',  'Instruksi Kerja K3L',           3, 'IK'),
	('K3L', 'ACU', 'Acuan K3L',                     3, 'ACU'),
	('K3L', 'FR',  'Formulir K3L',                  4, 'FR'),
	('ENV', 'PML', 'Pedoman Manajemen Lingkungan',  1, 'PDM'),
	('ENV', 'PRO', 'Prosedur ISO 14001',            2, 'PRO'),
	('ENV', 'SOP', 'SOP ISO 14001',                 3, 'SOP'),
	('ENV', 'IK',  'Instruksi Kerja ISO 14001',     3, 'IK'),
	('ENV', 'ACU', 'Acuan ISO 14001',               3, 'ACU'),
	('ENV', 'FR',  'Formulir ISO 14001',            4, 'FR'),
	('ENV', 'CS',  'Check List ISO 14001',          4, 'CS')
) AS V (SYS, CODE, NAME, LVL, QMS_LIKE)
WHERE EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM S WHERE S.MGMT_SYSTEM_CODE = V.SYS)
  AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_DOCUMENT D
                  WHERE D.MGMT_SYSTEM = V.SYS AND D.DOCUMENT_CODE = V.CODE AND ISNULL(D.DELETE_FLAG, 0) <> 2);
GO

-- 4. One active category per code within a system, as before P3 within the whole table
--    (deactivated, flag 1, and deleted, flag 2, may repeat a code)
UPDATE dbo.TB_M_DOCUMENT SET DELETE_FLAG = 0 WHERE DELETE_FLAG IS NULL;
GO
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_TB_M_DOCUMENT_SYSTEM_CODE' AND object_id = OBJECT_ID('dbo.TB_M_DOCUMENT'))
	DROP INDEX UX_TB_M_DOCUMENT_SYSTEM_CODE ON dbo.TB_M_DOCUMENT;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_TB_M_DOCUMENT_SYSTEM_CODE_ACTIVE' AND object_id = OBJECT_ID('dbo.TB_M_DOCUMENT'))
	CREATE UNIQUE INDEX UX_TB_M_DOCUMENT_SYSTEM_CODE_ACTIVE ON dbo.TB_M_DOCUMENT (MGMT_SYSTEM, DOCUMENT_CODE)
	WHERE DELETE_FLAG = 0;
GO

-- 5. The approval workflow of a category (P3): its own workflow first; the default workflow of the
--    level serves QMS categories only. A K3L / ENV category approves by its own guideline, so without
--    a workflow of its own it finds none (sp_WorkflowDoc_Create then refuses the document) instead of
--    taking the QMS chain silently. Replaces the version of WorkflowDoc_IsActive_Migration.sql.
CREATE OR ALTER FUNCTION dbo.fn_WorkflowDoc_FindHeader (@DOCUMENT_LEVEL INT, @DOCUMENT_ID INT, @CREATOR_LEVEL INT)
RETURNS TABLE
AS
RETURN
	SELECT TOP 1
		H.WORKFLOW_DOC_ID,
		CAST(CASE WHEN H.DOCUMENT_ID IS NULL THEN 0 ELSE 1 END AS BIT) AS IS_CATEGORY_WORKFLOW
	FROM dbo.TB_M_WORKFLOW_DOC_H H
	WHERE H.CREATOR_LEVEL = @CREATOR_LEVEL
	AND H.IS_ACTIVE = 1
	AND (
		(@DOCUMENT_ID IS NOT NULL AND H.DOCUMENT_ID = @DOCUMENT_ID)
		OR (H.DOCUMENT_ID IS NULL AND H.DOCUMENT_LEVEL = @DOCUMENT_LEVEL
		    AND (@DOCUMENT_ID IS NULL OR EXISTS (SELECT 1 FROM dbo.TB_M_DOCUMENT C
		                                         WHERE C.DOCUMENT_ID = @DOCUMENT_ID AND C.MGMT_SYSTEM = 'QMS')))
	)
	ORDER BY CASE WHEN H.DOCUMENT_ID IS NULL THEN 1 ELSE 0 END, H.WORKFLOW_DOC_ID;
GO
