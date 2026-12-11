-- =====================================================================
-- Management System P6 (2026-11-25): the departments that create a system's documents.
--
-- K3L and ENV documents are made only by their own department (SHE/ACU-SFH-01/005 Pengesahan Doc
-- K3L, SHE/ACU-ENV-02/006 Pengesahan Doc ISO 14001). Until now only a list of named creators
-- existed (TB_M_MGMT_SYSTEM_USER CREATOR), empty for both, so every user could create them.
-- The minimum maker per level (Div Head for a Manual ...) is not kept here: Approval Workflow Setup
-- has a workflow per category and creator level, and a K3L / ENV category has no QMS default to
-- fall back on, so a creator level without a workflow cannot submit (sp_WorkflowDoc_Create).
--
--   * TB_M_MGMT_SYSTEM_CREATOR_DEPT: the departments that create the system's documents. Their
--     people (and the head of their division) may create; nobody else, except the named creators.
--   * fn_MgmtSystem_CreateDenied: why a user may not create or revise a system's documents, NULL
--     when allowed. Used by sp_DocumentMaintenance_Insert and MgmtSystemService.CreatableSystems.
-- A system with no departments and no named creators stays open to everyone (QMS).
-- Idempotent - safe to run again. Run on DMS_NEW, then deploy sp_DocumentMaintenance_Insert.
-- =====================================================================
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID('dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT', 'U') IS NULL
	CREATE TABLE dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT (
		MGMT_SYSTEM_CODE VARCHAR(10)  NOT NULL,
		DEPARTMENT_ID    INT          NOT NULL,
		CREATED_BY       VARCHAR(255) NULL,
		CREATED_DT       DATETIME     NULL,
		CONSTRAINT PK_TB_M_MGMT_SYSTEM_CREATOR_DEPT PRIMARY KEY (MGMT_SYSTEM_CODE, DEPARTMENT_ID)
	);
GO

-- a first draft kept a minimum maker per level; dropped the same day (the workflow does it)
IF OBJECT_ID('dbo.TB_M_MGMT_SYSTEM_CREATOR_LEVEL', 'U') IS NOT NULL
	DROP TABLE dbo.TB_M_MGMT_SYSTEM_CREATOR_LEVEL;
DELETE P FROM dbo.TB_M_POSITION P
WHERE P.POSITION_NAME = 'Sekretariat SMK3' AND P.APPROVER_SCOPE = 'APPOINTMENT' AND P.CREATED_DT >= '2026-11-25'
  AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_APPOINTMENT A WHERE A.POSITION_ID = P.POSITION_ID)
  AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_D W WHERE W.POSITION_ID = P.POSITION_ID OR W.ALT_POSITION_ID = P.POSITION_ID)
  AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_USER_POS U WHERE U.POSITION_ID = P.POSITION_ID);
IF OBJECT_ID('dbo.fn_MgmtSystem_CreateDenied', 'FN') IS NOT NULL
	DROP FUNCTION dbo.fn_MgmtSystem_CreateDenied;
GO

CREATE FUNCTION dbo.fn_MgmtSystem_CreateDenied (@USERNAME VARCHAR(255), @SYS VARCHAR(10))
RETURNS VARCHAR(500)
AS
BEGIN
	DECLARE @HAS_DEPT BIT = CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT WHERE MGMT_SYSTEM_CODE = @SYS) THEN 1 ELSE 0 END;
	DECLARE @HAS_NAMED BIT = CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM_USER
		WHERE MGMT_SYSTEM_CODE = @SYS AND USER_ROLE = 'CREATOR') THEN 1 ELSE 0 END;

	-- open to everyone
	IF @HAS_DEPT = 0 AND @HAS_NAMED = 0 RETURN NULL;

	-- a named creator, from any department
	IF EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM_USER
		WHERE MGMT_SYSTEM_CODE = @SYS AND USER_ROLE = 'CREATOR' AND USERNAME = @USERNAME) RETURN NULL;

	-- someone in a creating department, or the head of its division (Div Head SHE)
	IF EXISTS (SELECT 1 FROM dbo.TB_M_USER_POS UP
		LEFT JOIN dbo.TB_M_POSITION P ON P.POSITION_ID = UP.POSITION_ID
		WHERE UP.USERNAME = @USERNAME
		  AND (UP.DEPARTMENT_ID IN (SELECT DEPARTMENT_ID FROM dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT WHERE MGMT_SYSTEM_CODE = @SYS)
		       OR (UP.DIVISION IN (SELECT D.DIVISION FROM dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT C
		                           JOIN dbo.TB_M_DEPARTMENT D ON D.DEPARTMENT_ID = C.DEPARTMENT_ID WHERE C.MGMT_SYSTEM_CODE = @SYS)
		           AND (UP.DEPARTMENT_ID IS NULL OR ISNULL(P.POSITION_LEVEL, 0) >= 4))))
		RETURN NULL;

	IF @HAS_DEPT = 0 RETURN 'Only the appointed creators may create or revise ' + @SYS + ' documents';
	RETURN 'Only ' + (SELECT STRING_AGG(D.DEPARTMENT_NAME, ' / ') FROM dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT C
	                  JOIN dbo.TB_M_DEPARTMENT D ON D.DEPARTMENT_ID = C.DEPARTMENT_ID WHERE C.MGMT_SYSTEM_CODE = @SYS)
	     + ' may create or revise ' + @SYS + ' documents';
END
GO

-- seed: K3L by Safety & Health Dept., ENV by Environment Dept. (only when the system has none yet)
INSERT INTO dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT (MGMT_SYSTEM_CODE, DEPARTMENT_ID, CREATED_BY, CREATED_DT)
SELECT V.SYS, D.DEPARTMENT_ID, 'migration', GETDATE()
FROM (VALUES ('K3L', 'SFH'), ('ENV', 'ENV')) V (SYS, DEPT)
JOIN dbo.TB_M_DEPARTMENT D ON D.DEPARTMENT_CODE = V.DEPT AND ISNULL(D.DELETE_FLAG, 0) = 0
WHERE EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM S WHERE S.MGMT_SYSTEM_CODE = V.SYS)
  AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT C WHERE C.MGMT_SYSTEM_CODE = V.SYS);
GO
