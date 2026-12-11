-- =====================================================================
-- Management System P5 (2026-11-21): the number pattern of each system moves from Master Data >
-- Management System to Master Data > Document Numbering, as a controlled setting:
--   * function MSEQUENCE-PATTERN (menu M00002-09) - who may change a pattern; given to DMS-ADMIN,
--     other roles can be granted it in Role settings later;
--   * TB_M_MGMT_SYSTEM_PATTERN_LOG - every change with its reason (who, when, from what to what,
--     how many documents the system had then), for audit.
-- Management System keeps the number code and shows the patterns read-only.
-- Idempotent - safe to run again. Run on DMS_NEW after the P4 migration.
-- =====================================================================
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID('dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG', 'U') IS NULL
	CREATE TABLE dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG (
		LOG_ID            INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_TB_M_MGMT_SYSTEM_PATTERN_LOG PRIMARY KEY,
		MGMT_SYSTEM_CODE  VARCHAR(10)   NOT NULL,
		OLD_PATTERNS      VARCHAR(100)  NULL,     -- "L1,L2,L3,L4" before the change
		NEW_PATTERNS      VARCHAR(100)  NOT NULL, -- after
		REASON            VARCHAR(500)  NOT NULL,
		DOCUMENTS         INT           NOT NULL, -- documents of the system at the time (they keep their numbers)
		CHANGED_BY        VARCHAR(50)   NOT NULL,
		CHANGED_DT        DATETIME      NOT NULL
	);
GO

INSERT INTO dbo.TB_M_FUNCTION (FUNCTION_ID, MENU_ID, FUNCTION_NAME, FUNCTION_DESC, CREATED_BY, CREATED_DT, DELETE_FLAG)
SELECT 'MSEQUENCE-PATTERN', 'M00002-09', 'Number Pattern', 'Change the number pattern of a management system', 'dms.admin', GETDATE(), 0
WHERE NOT EXISTS (SELECT 1 FROM dbo.TB_M_FUNCTION WHERE FUNCTION_ID = 'MSEQUENCE-PATTERN');

INSERT INTO dbo.TB_M_AUTH_FUNCTION (ROLE_ID, FUNCTION_ID, CREATED_BY, CREATED_DT)
SELECT 'DMS-ADMIN', 'MSEQUENCE-PATTERN', 'dms.admin', GETDATE()
WHERE NOT EXISTS (SELECT 1 FROM dbo.TB_M_AUTH_FUNCTION WHERE ROLE_ID = 'DMS-ADMIN' AND FUNCTION_ID = 'MSEQUENCE-PATTERN');
GO

-- A category code of a system at a level, for the example number in Document Numbering (MN for K3L
-- Level 1, PML for ENV): the usual code of that level first, else the first one. A system without
-- categories of its own (SMK3) shows the QMS one.
CREATE OR ALTER FUNCTION dbo.fn_MgmtSystem_SampleCode (@MGMT_SYSTEM VARCHAR(10), @LEVEL INT)
RETURNS TABLE
AS
RETURN
	SELECT TOP 1 C.DOCUMENT_CODE AS CODE
	FROM dbo.TB_M_DOCUMENT C
	WHERE C.[LEVEL] = @LEVEL AND C.DELETE_FLAG = 0
	  AND C.MGMT_SYSTEM = CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_M_DOCUMENT X WHERE X.MGMT_SYSTEM = @MGMT_SYSTEM AND X.DELETE_FLAG = 0)
	                           THEN @MGMT_SYSTEM ELSE 'QMS' END
	ORDER BY CASE C.DOCUMENT_CODE WHEN 'PDM' THEN 0 WHEN 'MN' THEN 0 WHEN 'PML' THEN 0 WHEN 'PRO' THEN 0
	                              WHEN 'SOP' THEN 0 WHEN 'FR' THEN 0 ELSE 1 END, C.DOCUMENT_CODE;
GO

-- Management System page follows the other master pages (2026-11-21): Deactivate / Activate and
-- Delete (an unused system only) under function MGMTSYSTEM-DELETE, granted like its Add / Edit.
INSERT INTO dbo.TB_M_FUNCTION (FUNCTION_ID, MENU_ID, FUNCTION_NAME, FUNCTION_DESC, CREATED_BY, CREATED_DT, DELETE_FLAG)
SELECT 'MGMTSYSTEM-DELETE', 'M00002-13', 'Delete', 'Management System Deactivate / Activate / Delete Function', 'dms.admin', GETDATE(), 0
WHERE NOT EXISTS (SELECT 1 FROM dbo.TB_M_FUNCTION WHERE FUNCTION_ID = 'MGMTSYSTEM-DELETE');

INSERT INTO dbo.TB_M_AUTH_FUNCTION (ROLE_ID, FUNCTION_ID, CREATED_BY, CREATED_DT)
SELECT R.ROLE_ID, 'MGMTSYSTEM-DELETE', 'dms.admin', GETDATE()
FROM (VALUES ('DMS-ADMIN'), ('SYS-ADMIN')) R(ROLE_ID)
WHERE NOT EXISTS (SELECT 1 FROM dbo.TB_M_AUTH_FUNCTION A WHERE A.ROLE_ID = R.ROLE_ID AND A.FUNCTION_ID = 'MGMTSYSTEM-DELETE');
GO
