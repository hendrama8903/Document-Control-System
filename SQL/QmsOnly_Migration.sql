-- =====================================================================
-- QMS only (2026-12-11, Hendra): the DMS goes back to one management system, QMS.
--
-- Removes what was added from 2026-11-19 on for other systems (K3L, ENV, SMK3, ...):
--   * Management System and Appointment: menus, functions, role rights, tables, functions;
--   * their document categories, approval workflows, positions and number counters;
--   * the columns MGMT_SYSTEM, PARENT_DOCUMENT_CODE, ALT_POSITION_ID and ALT_APPROVER.
-- Keeps Document Numbering for QMS: the format per level moves from TB_M_MGMT_SYSTEM to
-- TB_M_NUMBER_LEVEL (change log and scheduled change: TB_M_NUMBER_LEVEL_LOG). The counter keys
-- do not change, so numbers continue where they are.
--
-- It STOPS without changing anything when a document, revision, approval or QMS setting still
-- depends on another system (section 0 says which; the "insufficient number of arguments" lines
-- after it only come from checking the skipped statements). One transaction: all or nothing.
-- Safe to run again. Take a full backup first, and deploy the application of the same version:
-- the former application does not run on this schema (nor this one on the former schema).
-- Replaces the ManagementSystem_*.sql migrations, which stay as history - do not run them again.
--
-- Generated with the procedures of SQL/StoredProcedures appended (section 4).
-- =====================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- 0. Checks
DECLARE @MSG NVARCHAR(2000) = NULL, @N INT;
IF COL_LENGTH('dbo.TB_R_DOCUMENT', 'MGMT_SYSTEM') IS NULL OR OBJECT_ID('dbo.TB_M_MGMT_SYSTEM') IS NULL
	SET @MSG = N'QMS only: already applied (or the management systems were never installed). Nothing to do.';
ELSE
BEGIN
	EXEC sp_executesql N'SELECT @N = COUNT(*) FROM dbo.TB_R_DOCUMENT WHERE ISNULL(NULLIF(MGMT_SYSTEM, ''''), ''QMS'') <> ''QMS'' OR NULLIF(PARENT_DOCUMENT_CODE, '''') IS NOT NULL', N'@N INT OUTPUT', @N OUTPUT;
	IF @N > 0 SET @MSG = CONCAT(N'STOPPED: ', @N, N' document(s) of another management system, or with a parent document (TB_R_DOCUMENT).');
	EXEC sp_executesql N'SELECT @N = COUNT(*) FROM dbo.TB_R_DOCUMENT_HISTORY WHERE ISNULL(NULLIF(MGMT_SYSTEM, ''''), ''QMS'') <> ''QMS'' OR NULLIF(PARENT_DOCUMENT_CODE, '''') IS NOT NULL', N'@N INT OUTPUT', @N OUTPUT;
	IF @N > 0 SET @MSG = CONCAT(N'STOPPED: ', @N, N' former revision(s) of another management system, or with a parent document (TB_R_DOCUMENT_HISTORY).');
	EXEC sp_executesql N'SELECT @N = COUNT(*) FROM (SELECT DOCUMENT_ID FROM dbo.TB_R_DOCUMENT UNION ALL SELECT DOCUMENT_ID FROM dbo.TB_R_DOCUMENT_HISTORY UNION ALL SELECT DOCUMENT_ID FROM dbo.TB_M_REFERENCE_ACCESS) X JOIN dbo.TB_M_DOCUMENT C ON C.DOCUMENT_ID = X.DOCUMENT_ID WHERE C.MGMT_SYSTEM <> ''QMS''', N'@N INT OUTPUT', @N OUTPUT;
	IF @N > 0 SET @MSG = CONCAT(N'STOPPED: ', @N, N' document(s) or reference access(es) use a category of another management system.');
	EXEC sp_executesql N'SELECT @N = COUNT(*) FROM dbo.TB_R_APPROVAL_D WHERE ALT_APPROVER IS NOT NULL', N'@N INT OUTPUT', @N OUTPUT;
	IF @N > 0 SET @MSG = CONCAT(N'STOPPED: ', @N, N' approval step(s) with an alternate approver.');
	EXEC sp_executesql N'SELECT @N = COUNT(*) FROM dbo.TB_M_WORKFLOW_DOC_D D JOIN dbo.TB_M_WORKFLOW_DOC_H H ON H.WORKFLOW_DOC_ID = D.WORKFLOW_DOC_ID
		LEFT JOIN dbo.TB_M_DOCUMENT C ON C.DOCUMENT_ID = H.DOCUMENT_ID LEFT JOIN dbo.TB_M_POSITION P ON P.POSITION_ID = D.POSITION_ID
		WHERE ISNULL(C.MGMT_SYSTEM, ''QMS'') = ''QMS'' AND (D.ALT_POSITION_ID IS NOT NULL OR P.APPROVER_SCOPE = ''APPOINTMENT'')', N'@N INT OUTPUT', @N OUTPUT;
	IF @N > 0 SET @MSG = CONCAT(N'STOPPED: ', @N, N' step(s) of a QMS approval workflow use an appointed position or an alternative position. Change them in Approval Workflow Setup first.');
	EXEC sp_executesql N'SELECT @N = COUNT(*) FROM (VALUES (1), (2), (3), (4)) L (N) WHERE dbo.fn_NumberFormat_Template(''QMS'', L.N) IS NULL
		OR dbo.fn_NumberFormat_Template(''QMS'', L.N) LIKE ''%{SYSTEM}%'' OR dbo.fn_NumberFormat_Template(''QMS'', L.N) LIKE ''%{PARENT}%''', N'@N INT OUTPUT', @N OUTPUT;
	IF @N > 0 SET @MSG = N'STOPPED: a QMS level has no number format, or one with {SYSTEM} or {PARENT}. Change it in Document Numbering first.';
	EXEC sp_executesql N'SELECT @N = COUNT(*) FROM dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG G JOIN dbo.TB_M_NUMBER_FORMAT F ON '','' + G.NEW_PATTERNS + '','' LIKE ''%,'' + F.FORMAT_CODE + '',%''
		WHERE G.MGMT_SYSTEM_CODE = ''QMS'' AND G.STATUS = ''SCHEDULED'' AND (F.TEMPLATE LIKE ''%{SYSTEM}%'' OR F.TEMPLATE LIKE ''%{PARENT}%'')', N'@N INT OUTPUT', @N OUTPUT;
	IF @N > 0 SET @MSG = N'STOPPED: a scheduled QMS number format change uses {SYSTEM} or {PARENT}. Cancel it in Document Numbering first.';
END
IF @MSG IS NOT NULL
BEGIN
	IF @MSG LIKE N'STOPPED%' RAISERROR(@MSG, 16, 1) ELSE PRINT @MSG;
	SET NOEXEC ON;   -- the batches below are skipped; switched off again at the end
END
GO
BEGIN TRANSACTION;
GO

-- 1. Number format per level (was NUMBER_PATTERN_L1..L4 of TB_M_MGMT_SYSTEM)
CREATE TABLE dbo.TB_M_NUMBER_LEVEL (
	LEVEL_CODE   INT         NOT NULL CONSTRAINT PK_TB_M_NUMBER_LEVEL PRIMARY KEY,
	FORMAT_CODE  VARCHAR(20) NOT NULL,   -- TB_M_NUMBER_FORMAT
	CHANGED_BY   VARCHAR(255) NULL,
	CHANGED_DT   DATETIME     NULL);
-- every change of the formats, "L1,L2,L3,L4"; a SCHEDULED one waits for its EFFECTIVE_DATE
CREATE TABLE dbo.TB_M_NUMBER_LEVEL_LOG (
	LOG_ID         INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_TB_M_NUMBER_LEVEL_LOG PRIMARY KEY,
	OLD_FORMATS    VARCHAR(100) NULL,
	NEW_FORMATS    VARCHAR(100) NOT NULL,
	REASON         VARCHAR(500) NOT NULL,
	DOCUMENTS      INT          NOT NULL,
	CHANGED_BY     VARCHAR(50)  NOT NULL,
	CHANGED_DT     DATETIME     NOT NULL,
	EFFECTIVE_DATE DATE         NULL,
	STATUS         VARCHAR(10)  NULL,    -- APPLIED / SCHEDULED / CANCELLED
	CANCELLED_BY   VARCHAR(255) NULL,
	CANCELLED_DT   DATETIME     NULL);
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
EXEC (N'INSERT INTO dbo.TB_M_NUMBER_LEVEL (LEVEL_CODE, FORMAT_CODE, CHANGED_BY, CHANGED_DT)
	SELECT L.N, dbo.fn_MgmtSystem_NumberPattern(''QMS'', L.N), ''migration'', GETDATE() FROM (VALUES (1), (2), (3), (4)) L (N);
INSERT INTO dbo.TB_M_NUMBER_LEVEL_LOG (OLD_FORMATS, NEW_FORMATS, REASON, DOCUMENTS, CHANGED_BY, CHANGED_DT, EFFECTIVE_DATE, STATUS, CANCELLED_BY, CANCELLED_DT)
	SELECT OLD_PATTERNS, NEW_PATTERNS, REASON, DOCUMENTS, CHANGED_BY, CHANGED_DT, EFFECTIVE_DATE, STATUS, CANCELLED_BY, CANCELLED_DT
	FROM dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG WHERE MGMT_SYSTEM_CODE = ''QMS'' ORDER BY LOG_ID;');
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO

-- 2. Data of the other systems
EXEC (N'
DECLARE @CAT TABLE (ID INT PRIMARY KEY);
INSERT INTO @CAT SELECT DOCUMENT_ID FROM dbo.TB_M_DOCUMENT WHERE MGMT_SYSTEM <> ''QMS'';
DELETE D FROM dbo.TB_M_WORKFLOW_DOC_D D JOIN dbo.TB_M_WORKFLOW_DOC_H H ON H.WORKFLOW_DOC_ID = D.WORKFLOW_DOC_ID WHERE H.DOCUMENT_ID IN (SELECT ID FROM @CAT);
DELETE FROM dbo.TB_M_WORKFLOW_DOC_H WHERE DOCUMENT_ID IN (SELECT ID FROM @CAT);
DELETE FROM dbo.TB_M_EXCEL_TEMPLATE WHERE DOCUMENT_ID IN (SELECT ID FROM @CAT);
DELETE FROM dbo.TB_M_STAMP_LAYOUT   WHERE DOCUMENT_ID IN (SELECT ID FROM @CAT);
DELETE FROM dbo.TB_M_DOCUMENT       WHERE DOCUMENT_ID IN (SELECT ID FROM @CAT);
DELETE FROM dbo.TB_M_USER_POS WHERE POSITION_ID IN (SELECT POSITION_ID FROM dbo.TB_M_POSITION WHERE APPROVER_SCOPE = ''APPOINTMENT'');
DELETE FROM dbo.TB_M_POSITION WHERE APPROVER_SCOPE = ''APPOINTMENT'';
-- counters built on a number code (HMMI/PRO/K3L); a code that is also a QMS process code is left alone
DELETE Q FROM dbo.TB_M_SEQUENCE Q JOIN dbo.TB_M_MGMT_SYSTEM S ON S.MGMT_SYSTEM_CODE <> ''QMS'' AND NULLIF(S.NUMBER_CODE, '''') IS NOT NULL
WHERE Q.SEQ_TYPE = ''DOC_NO'' AND ''/'' + Q.SEQ_CODE + ''/'' LIKE ''%/%/'' + S.NUMBER_CODE + ''/%''
  AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_SYSTEM P WHERE P.SYSTEM_TYPE = ''PROCESS_CODE'' AND P.SYSTEM_CODE = S.NUMBER_CODE);
DELETE FROM dbo.TB_M_NUMBER_FORMAT WHERE TEMPLATE LIKE ''%{SYSTEM}%'' OR TEMPLATE LIKE ''%{PARENT}%'';');

DECLARE @MENU TABLE (ID VARCHAR(50) PRIMARY KEY);
INSERT INTO @MENU SELECT MENU_ID FROM dbo.TB_M_MENU WHERE MENU_URL IN ('/ManagementSystem/Index', '/Appointment/Index');
DELETE FROM dbo.TB_M_AUTH_FUNCTION WHERE FUNCTION_ID IN (SELECT FUNCTION_ID FROM dbo.TB_M_FUNCTION WHERE MENU_ID IN (SELECT ID FROM @MENU));
DELETE FROM dbo.TB_M_FUNCTION  WHERE MENU_ID IN (SELECT ID FROM @MENU);
DELETE FROM dbo.TB_M_AUTH_MENU WHERE MENU_ID IN (SELECT ID FROM @MENU);
DELETE FROM dbo.TB_M_MENU      WHERE MENU_ID IN (SELECT ID FROM @MENU);
UPDATE dbo.TB_M_FUNCTION SET FUNCTION_NAME = 'Number Format', FUNCTION_DESC = 'Change the number format of a document level' WHERE FUNCTION_ID = 'MSEQUENCE-PATTERN';
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO

-- 3. Functions
-- The format a level is numbered with (Level 1-4; other levels: NULL = no number). A scheduled
-- change whose date has come counts from that day, before NumberLevelService moves it in.
CREATE OR ALTER FUNCTION dbo.fn_NumberLevel_Format (@LEVEL INT)
RETURNS VARCHAR(20)
AS
BEGIN
	DECLARE @P VARCHAR(20), @DUE VARCHAR(200);
	IF @LEVEL IS NULL OR @LEVEL NOT BETWEEN 1 AND 4 RETURN NULL;
	SELECT @P = FORMAT_CODE FROM dbo.TB_M_NUMBER_LEVEL WHERE LEVEL_CODE = @LEVEL;
	SELECT TOP 1 @DUE = NEW_FORMATS FROM dbo.TB_M_NUMBER_LEVEL_LOG
	WHERE STATUS = 'SCHEDULED' AND EFFECTIVE_DATE <= CAST(GETDATE() AS DATE)
	ORDER BY EFFECTIVE_DATE DESC, LOG_ID DESC;
	IF @DUE IS NOT NULL
		SET @P = ISNULL(NULLIF(PARSENAME(REPLACE(@DUE, ',', '.'), 5 - @LEVEL), ''), @P);
	RETURN @P;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- the template a level is numbered with
CREATE OR ALTER FUNCTION dbo.fn_NumberFormat_Template (@LEVEL INT)
RETURNS VARCHAR(200)
AS
BEGIN
	RETURN (SELECT TEMPLATE FROM dbo.TB_M_NUMBER_FORMAT WHERE FORMAT_CODE = dbo.fn_NumberLevel_Format(@LEVEL));
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- The counter key of a number: the text before "/001" for a template ending in /{SEQ:3}, else the
-- number with its sequence marker ("HMMI/PDM/{#4}/2026"). NULL when a required part is missing or
-- the template is not valid.
CREATE OR ALTER FUNCTION dbo.fn_NumberFormat_Key (
	@TEMPLATE VARCHAR(200), @COMPANY VARCHAR(50), @CATEGORY VARCHAR(50), @DATE DATE,
	@PROCESS VARCHAR(50), @DIVISION VARCHAR(50), @DEPARTMENT VARCHAR(50), @SECTION VARCHAR(50))
RETURNS VARCHAR(100)
AS
BEGIN
	IF NULLIF(@TEMPLATE, '') IS NULL RETURN NULL;
	DECLARE @R VARCHAR(400) = @TEMPLATE, @P INT, @E INT, @W INT, @TOKEN VARCHAR(20);

	-- required parts
	IF CHARINDEX('{COMPANY}', @R) > 0    BEGIN IF NULLIF(@COMPANY, '') IS NULL RETURN NULL;    SET @R = REPLACE(@R, '{COMPANY}', @COMPANY); END
	IF CHARINDEX('{CATEGORY}', @R) > 0   BEGIN IF NULLIF(@CATEGORY, '') IS NULL RETURN NULL;   SET @R = REPLACE(@R, '{CATEGORY}', @CATEGORY); END
	IF CHARINDEX('{PROCESS}', @R) > 0    BEGIN IF NULLIF(@PROCESS, '') IS NULL RETURN NULL;    SET @R = REPLACE(@R, '{PROCESS}', @PROCESS); END
	IF CHARINDEX('{DIVISION}', @R) > 0   BEGIN IF NULLIF(@DIVISION, '') IS NULL RETURN NULL;   SET @R = REPLACE(@R, '{DIVISION}', @DIVISION); END
	IF CHARINDEX('{DEPARTMENT}', @R) > 0 BEGIN IF NULLIF(@DEPARTMENT, '') IS NULL RETURN NULL; SET @R = REPLACE(@R, '{DEPARTMENT}', @DEPARTMENT); END
	IF CHARINDEX('{SECTION}', @R) > 0    BEGIN IF NULLIF(@SECTION, '') IS NULL RETURN NULL;    SET @R = REPLACE(@R, '{SECTION}', @SECTION); END
	IF CHARINDEX('{YEAR}', @R) > 0 OR CHARINDEX('{YY}', @R) > 0 OR CHARINDEX('{MONTH}', @R) > 0
	BEGIN
		IF @DATE IS NULL RETURN NULL;
		SET @R = REPLACE(@R, '{YEAR}', CAST(YEAR(@DATE) AS VARCHAR(4)));
		SET @R = REPLACE(@R, '{YY}', RIGHT(CAST(YEAR(@DATE) AS VARCHAR(4)), 2));
		SET @R = REPLACE(@R, '{MONTH}', RIGHT('0' + CAST(MONTH(@DATE) AS VARCHAR(2)), 2));
	END

	-- the sequence: exactly one, 1-6 digits -> marker {#n}
	SET @P = CHARINDEX('{SEQ', @R);
	IF @P = 0 RETURN NULL;
	SET @E = CHARINDEX('}', @R, @P);
	IF @E = 0 RETURN NULL;
	SET @TOKEN = SUBSTRING(@R, @P, @E - @P + 1);
	SET @W = CASE WHEN @TOKEN = '{SEQ}' THEN 3 WHEN @TOKEN LIKE '{SEQ:[1-6]}' THEN CAST(SUBSTRING(@TOKEN, 6, 1) AS INT) END;
	IF @W IS NULL RETURN NULL;
	SET @R = STUFF(@R, @P, @E - @P + 1, '{#' + CAST(@W AS VARCHAR(1)) + '}');
	IF CHARINDEX('{SEQ', @R) > 0 RETURN NULL;

	-- an unknown token left
	IF CHARINDEX('{', REPLACE(@R, '{#' + CAST(@W AS VARCHAR(1)) + '}', '')) > 0 OR CHARINDEX('}', REPLACE(@R, '{#' + CAST(@W AS VARCHAR(1)) + '}', '')) > 0
		RETURN NULL;

	-- the former shape keeps the former key, so its counters continue
	IF RIGHT(@R, 5) = '/{#3}' RETURN LEFT(@R, LEN(@R) - 5);
	RETURN @R;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- The counter key of a new number of a level.
CREATE OR ALTER FUNCTION dbo.fn_DocumentNumber_Prefix (
	@LEVEL INT, @COMPANY_CODE VARCHAR(50), @DOC_CODE VARCHAR(50),
	@PROCESS_CODE VARCHAR(50), @DIVISION VARCHAR(50), @DEPARTMENT_CODE VARCHAR(50),
	@SECTION_CODE VARCHAR(50), @DOCUMENT_DATE DATE)
RETURNS VARCHAR(100)
AS
BEGIN
	RETURN dbo.fn_NumberFormat_Key(dbo.fn_NumberFormat_Template(@LEVEL), @COMPANY_CODE, @DOC_CODE, @DOCUMENT_DATE, @PROCESS_CODE,
		@DIVISION, @DEPARTMENT_CODE, @SECTION_CODE);
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- Document Control = role DOC-CONTROL or DMS-ADMIN (2026-11-17), not the department flag.
CREATE OR ALTER FUNCTION [dbo].[fn_User_IsDocumentControl] (@USERNAME VARCHAR(50))
RETURNS BIT
AS
BEGIN
	IF EXISTS (SELECT 1 FROM dbo.TB_M_USER WHERE USERNAME = @USERNAME AND ROLE_ID IN ('DMS-ADMIN', 'DOC-CONTROL')) RETURN 1;
	RETURN 0;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- The approval workflow of a category: its own workflow first, else the default of its level.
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
		OR (H.DOCUMENT_ID IS NULL AND H.DOCUMENT_LEVEL = @DOCUMENT_LEVEL)
	)
	ORDER BY CASE WHEN H.DOCUMENT_ID IS NULL THEN 1 ELSE 0 END, H.WORKFLOW_DOC_ID;
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- =====================================================================
-- Alasan user boleh melihat dokumen (0 = tidak boleh). Isi butir 1-4 sama persis dengan
-- fn_Document_CanView sebelumnya (RoleRedesign_2026_Migration.sql); butir 5 baru.
--   1 Document Control           2 pembuat / approver / divisi "Mengetahui"
--   3 didistribusikan             4 satu divisi (bukan Rahasia)
--   5 Reference Access (view only, bukan Rahasia, revisi aktif Approved/Published)
-- Yang pertama cocok yang dipakai, jadi 5 hanya muncul kalau user tidak punya hak lain;
-- itulah yang membuat download/print ditolak (lihat DocumentAccessService.IsReferenceOnly).
-- =====================================================================
CREATE OR ALTER FUNCTION [dbo].[fn_Document_AccessReason] (@USERNAME VARCHAR(50), @DOCUMENT_TRANSACTION_ID INT)
RETURNS TINYINT
AS
BEGIN
	IF @USERNAME IS NULL OR @DOCUMENT_TRANSACTION_ID IS NULL RETURN 0;

	DECLARE @DIVISION VARCHAR(50), @CLASSIFIED VARCHAR(10), @STATUS VARCHAR(10), @DELETED INT,
	        @CREATOR VARCHAR(255), @CREATED_BY VARCHAR(255), @APPROVAL_ID INT, @FOUND BIT = 0,
	        @DEPARTMENT INT, @CATEGORY INT, @IS_HISTORY BIT = 0;

	SELECT @DIVISION = DIVISION, @CLASSIFIED = CLASSIFIED, @STATUS = [STATUS], @DELETED = ISNULL(DELETE_FLAG, 0),
	       @CREATOR = DOCUMENT_CREATOR, @CREATED_BY = CREATED_BY, @APPROVAL_ID = APPROVAL_ID, @FOUND = 1,
	       @DEPARTMENT = DEPARTMENT, @CATEGORY = DOCUMENT_ID
	FROM dbo.TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @DOCUMENT_TRANSACTION_ID;

	IF @FOUND = 0
		SELECT TOP 1 @DIVISION = DIVISION, @CLASSIFIED = CLASSIFIED, @STATUS = [STATUS], @DELETED = 0,
		       @CREATOR = DOCUMENT_CREATOR, @CREATED_BY = CREATED_BY, @APPROVAL_ID = APPROVAL_ID, @FOUND = 1,
		       @IS_HISTORY = 1
		FROM dbo.TB_R_DOCUMENT_HISTORY WHERE DOCUMENT_TRANSACTION_ID = @DOCUMENT_TRANSACTION_ID
		ORDER BY DOCUMENT_HISTORY_ID DESC;

	IF @FOUND = 0 RETURN 0;

	-- 1. Document Control
	IF dbo.fn_User_IsDocumentControl(@USERNAME) = 1 RETURN 1;

	-- 2. pembuat, approver, divisi "Mengetahui"
	IF @CREATOR = @USERNAME OR @CREATED_BY = @USERNAME RETURN 2;
	IF EXISTS (SELECT 1 FROM dbo.TB_R_APPROVAL_D WHERE APPROVAL_ID = @APPROVAL_ID AND APPROVER = @USERNAME) RETURN 2;
	IF EXISTS (SELECT 1 FROM dbo.TB_R_DOCUMENT_RELATED_DIVISION R
	           WHERE R.DOCUMENT_TRANSACTION_ID = @DOCUMENT_TRANSACTION_ID
	             AND R.DIVISION_CODE IN (SELECT DIVISION FROM dbo.TB_M_USER_POS WHERE USERNAME = @USERNAME)) RETURN 2;

	-- 3. didistribusikan ke department / divisi user
	IF EXISTS (SELECT 1 FROM dbo.TB_R_DOCUMENT_DISTRIBUTION DD
	           WHERE DD.DOCUMENT_TRANSACTION_ID = @DOCUMENT_TRANSACTION_ID AND DD.STATUS = 1
	             AND (DD.DEPARTMENT_ID IN (SELECT DEPARTMENT_ID FROM dbo.TB_M_USER_POS WHERE USERNAME = @USERNAME)
	                  OR DD.DEPARTMENT_ID IN (SELECT DEPARTMENT_ID FROM dbo.TB_M_DEPARTMENT
	                                          WHERE DIVISION IN (SELECT DIVISION FROM dbo.TB_M_USER_POS WHERE USERNAME = @USERNAME)))) RETURN 3;

	-- Rahasia berhenti di sini
	IF @CLASSIFIED = '2' RETURN 0;

	-- 4. satu divisi (Document Preparation)
	IF @DIVISION IN (SELECT DIVISION FROM dbo.TB_M_USER_POS WHERE USERNAME = @USERNAME) RETURN 4;

	-- 5. Reference Access (2026-11-18): revisi aktif yang sah, user diberi hak baca atas
	--    departemen pemilik (dan kategorinya), di dalam masa berlaku. Per orang, bukan per
	--    departemen: pindah departemen tidak membawa atau menghilangkan akses ini.
	IF @IS_HISTORY = 0 AND @DELETED = 0 AND @STATUS IN ('1', '5')
	   AND EXISTS (SELECT 1 FROM dbo.TB_M_REFERENCE_ACCESS RA
	               WHERE RA.VIEWER_USERNAME = @USERNAME AND RA.OWNER_DEPARTMENT_ID = @DEPARTMENT AND RA.[STATUS] = 1
	                 AND (RA.DOCUMENT_ID IS NULL OR RA.DOCUMENT_ID = @CATEGORY)
	                 AND CAST(GETDATE() AS DATE) BETWEEN RA.VALID_FROM AND RA.VALID_TO)
		RETURN 5;

	RETURN 0;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- The holder of a position for a document: the creator where the step is theirs, else whoever
-- holds the position within its scope.
CREATE OR ALTER FUNCTION dbo.fn_WorkflowDoc_PositionHolder (
	@POSITION_ID INT, @FIRST_STEP BIT, @SAME_DEPT BIT,
	@C_USERNAME VARCHAR(50), @C_POSITION_ID INT, @C_POSITION_LEVEL INT, @C_DIVISION VARCHAR(50),
	@DIVISION VARCHAR(50), @DEPARTMENT_ID INT, @SECTION_ID INT)
RETURNS TABLE
AS
RETURN
	SELECT TOP 1 X.USERNAME
	FROM dbo.TB_M_POSITION P
	CROSS APPLY (
		-- The creator: the first step ("Dibuat", PIC) when the position has the creator's level;
		-- any step of their own position inside their own department (or company / own division scope).
		SELECT @C_USERNAME AS USERNAME, 0 AS ORD
		WHERE @C_USERNAME IS NOT NULL
		  AND ((@FIRST_STEP = 1 AND P.POSITION_LEVEL = @C_POSITION_LEVEL)
		       OR (@POSITION_ID = @C_POSITION_ID
		           AND (@SAME_DEPT = 1 OR @FIRST_STEP = 1 OR P.APPROVER_SCOPE = 'COMPANY'
		                OR (P.APPROVER_SCOPE = 'DIVISION' AND @C_DIVISION = @DIVISION))))
		UNION ALL
		SELECT UP.USERNAME, 1 AS ORD
		FROM dbo.TB_M_USER_POS UP
		WHERE UP.POSITION_ID = @POSITION_ID
		AND (
			P.APPROVER_SCOPE = 'COMPANY'
			OR (P.APPROVER_SCOPE = 'DIVISION'   AND UP.DIVISION = @DIVISION)
			OR (P.APPROVER_SCOPE = 'DEPARTMENT' AND UP.DIVISION = @DIVISION AND UP.DEPARTMENT_ID = @DEPARTMENT_ID)
			OR (P.APPROVER_SCOPE = 'SECTION'    AND UP.DIVISION = @DIVISION AND UP.DEPARTMENT_ID = @DEPARTMENT_ID
			    AND (UP.SECTION_ID = @SECTION_ID OR (@SECTION_ID IS NULL AND @SAME_DEPT = 0)))
		)
	) X
	WHERE P.POSITION_ID = @POSITION_ID
	ORDER BY X.ORD, X.USERNAME;
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- The steps of a workflow with their approvers; a step whose approver already signed an earlier
-- one is merged (IS_DUPLICATE).
CREATE OR ALTER FUNCTION dbo.fn_WorkflowDoc_Steps (
    @WORKFLOW_DOC_ID INT, @DOCUMENT_CREATOR VARCHAR(50),
    @DIVISION VARCHAR(50), @DEPARTMENT_ID INT, @SECTION_ID INT)
RETURNS TABLE
AS
RETURN
	WITH B AS (
		SELECT
			D.WORKFLOW_SEQ,
			D.POSITION_ID,
			P.POSITION_NAME,
			P.APPROVER_SCOPE,
			D.LABEL,
			D.IS_MANDATORY,
			A.USERNAME AS APPROVER
		FROM dbo.TB_M_WORKFLOW_DOC_D D
		LEFT JOIN dbo.TB_M_POSITION P ON P.POSITION_ID = D.POSITION_ID
		OUTER APPLY dbo.fn_WorkflowDoc_Creator(@DOCUMENT_CREATOR) C
		OUTER APPLY (
			SELECT
				COALESCE(@DIVISION, C.DIVISION) AS DIVISION,
				COALESCE(@DEPARTMENT_ID, C.DEPARTMENT_ID) AS DEPARTMENT_ID,
				CASE WHEN @SECTION_ID IS NOT NULL THEN @SECTION_ID
				     WHEN @DEPARTMENT_ID IS NULL OR @DEPARTMENT_ID = C.DEPARTMENT_ID THEN C.SECTION_ID END AS SECTION_ID,
				CAST(CASE WHEN @DEPARTMENT_ID IS NULL OR @DEPARTMENT_ID = C.DEPARTMENT_ID THEN 1 ELSE 0 END AS BIT) AS SAME_DEPT,
				CAST(CASE WHEN D.WORKFLOW_SEQ = (SELECT MIN(F.WORKFLOW_SEQ) FROM dbo.TB_M_WORKFLOW_DOC_D F WHERE F.WORKFLOW_DOC_ID = @WORKFLOW_DOC_ID)
				     THEN 1 ELSE 0 END AS BIT) AS FIRST_STEP
		) O
		OUTER APPLY dbo.fn_WorkflowDoc_PositionHolder(D.POSITION_ID, O.FIRST_STEP, O.SAME_DEPT,
			C.USERNAME, C.POSITION_ID, C.POSITION_LEVEL, C.DIVISION, O.DIVISION, O.DEPARTMENT_ID, O.SECTION_ID) A
		WHERE D.WORKFLOW_DOC_ID = @WORKFLOW_DOC_ID
	)
	SELECT
		B.WORKFLOW_SEQ,
		B.POSITION_ID,
		B.POSITION_NAME,
		B.APPROVER_SCOPE,
		B.LABEL,
		CAST(CASE WHEN DUP.X = 1 THEN 0 ELSE B.IS_MANDATORY END AS BIT) AS IS_MANDATORY,
		CASE WHEN DUP.X = 1 THEN NULL ELSE B.APPROVER END AS APPROVER,
		CAST(ISNULL(DUP.X, 0) AS BIT) AS IS_DUPLICATE
	FROM B
	OUTER APPLY (
		SELECT TOP 1 1 AS X FROM B E
		WHERE E.WORKFLOW_SEQ < B.WORKFLOW_SEQ AND E.APPROVER = B.APPROVER
	) DUP;
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO

-- 4. Stored procedures
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_generate_doc_no]
  @pDocLevel AS varchar(10),
	@pDivCode AS varchar(10),
	@pDeptCode AS varchar(10),
	@pSectionCode AS varchar(10),
	@pDocCode AS varchar(10),
  @pProcessCode AS varchar(10),
  @pCompanyCode AS varchar(10),
	@pDate AS DATE,
	@pManualSeq AS INT = NULL,
	@pDocNo AS VARCHAR (25) OUTPUT,
	@pReturnMsg AS VARCHAR(500) OUTPUT

AS
BEGIN
	DECLARE @vDocNo VARCHAR(100);
	DECLARE @vSeq1 int ;
	DECLARE @vSeqType VARCHAR(50);

	Set @vSeqType = 'DOC_NO';
	set @vSeq1 = 0;
	SET @pReturnMsg = NULL;

	-- the format of this level (TB_M_NUMBER_LEVEL, dbo.fn_NumberLevel_Format) builds the number
	SET @vDocNo = dbo.fn_DocumentNumber_Prefix(@pDocLevel, @pCompanyCode, @pDocCode, @pProcessCode,
		@pDivCode, @pDeptCode, @pSectionCode, @pDate);
	IF @vDocNo IS NULL
	BEGIN
		SET @pReturnMsg = 'ERROR: The document number could not be made: a part its format needs is missing (category, process, department or section).';
		RETURN;
	END

	-- Number formats (P9, 2026-11-26): @vDocNo is now the counter KEY of the format - the text before
	-- "/001" for the former shape, or the number with its sequence marker ("HMMI/PDM/{#4}/2026") for
	-- another one. dbo.fn_NumberFormat_Compose puts the sequence in (padded, never cut).
	DECLARE @vKey VARCHAR(100) = @vDocNo;

	-- the number has to fit TB_R_DOCUMENT.DOCUMENT_CODE (25): never cut it short
	IF LEN(dbo.fn_NumberFormat_Compose(@vKey, 1)) > 25
	BEGIN
		SET @pReturnMsg = 'ERROR: The document number ' + dbo.fn_NumberFormat_Compose(@vKey, 1) + ' is longer than 25 characters. Use shorter codes or a shorter number format.';
		RETURN;
	END

	IF @pManualSeq IS NOT NULL
	BEGIN
		-- Manual (Jul 2026): user pilih sendiri nomor urutnya, mis. untuk
		-- mengisi nomor yang bolong karena draft lama dihapus. Wajib dicek
		-- belum dipakai dokumen aktif lain dengan prefix yang sama, lalu
		-- counter TB_M_SEQUENCE disamakan NAIK kalau nomor manual ini
		-- melebihi counter saat ini - supaya nomor "Generated" berikutnya
		-- untuk prefix yang sama tidak akan pernah tabrakan dengan nomor
		-- manual ini. Kalau nomor manual ini mengisi nomor bolong yang lebih
		-- kecil dari counter, counter TIDAK disentuh.
		IF @pManualSeq < 1 OR @pManualSeq > 99999
		BEGIN
			SET @pReturnMsg = 'ERROR: Manual document number must be between 1 and 99999.';
			RETURN;
		END

		SET @vDocNo = dbo.fn_NumberFormat_Compose(@vKey, @pManualSeq);
		IF LEN(@vDocNo) > 25
		BEGIN
			SET @pReturnMsg = 'ERROR: The document number ' + @vDocNo + ' is longer than 25 characters.';
			RETURN;
		END

		-- Concurrency guard (Aug 2026): without this, two callers requesting the same
		-- manual number at nearly the same time can both pass the "already in use"
		-- check below before either one has reserved it, and both go on to insert a
		-- live document with the identical DOCUMENT_CODE - reproduced and confirmed
		-- with a deliberately delayed test copy of this procedure (two concurrent
		-- sessions both got "ITD/SOP-APP-02/099" back with no error). sp_getapplock
		-- with @LockOwner='Transaction' ties the lock to the CALLER's transaction -
		-- sp_DocumentMaintenance_Insert always runs inside a transaction started by
		-- DocumentMaintenanceController, so the lock stays held through the actual
		-- INSERT INTO TB_R_DOCUMENT that happens later, back in the caller, not just
		-- for the duration of this procedure.
		IF @@TRANCOUNT = 0
		BEGIN
			SET @pReturnMsg = 'ERROR: Manual document numbering must run inside a transaction.';
			RETURN;
		END

		DECLARE @lockResult INT;
		EXEC @lockResult = sp_getapplock
			@Resource = @vDocNo,
			@LockMode = 'Exclusive',
			@LockOwner = 'Transaction',
			@LockTimeout = 10000;

		IF @lockResult < 0
		BEGIN
			SET @pReturnMsg = 'ERROR: Document number ' + @vDocNo + ' is currently being reserved by another request - please try again.';
			RETURN;
		END

		DECLARE @seqPrefix VARCHAR(100) = @vKey;
		DECLARE @curSeq INT;

		-- Concurrency (2026-11-21): lock the prefix's counter BEFORE the "already in use" check.
		-- An automatic number under the same prefix holds this row (sp_GetNextSeqNo, UPDLOCK +
		-- HOLDLOCK) until its document is committed, so a manual request for that same number now
		-- waits for it and then sees it in use, instead of checking too early and colliding with
		-- the unique index. The applock above only guarded manual against manual.
		SELECT @curSeq = SEQ_NO FROM TB_M_SEQUENCE WITH (UPDLOCK, HOLDLOCK)
		WHERE SEQ_TYPE = @vSeqType AND SEQ_CODE = @seqPrefix;

		IF EXISTS (
			SELECT 1 FROM TB_R_DOCUMENT
			WHERE DOCUMENT_CODE = @vDocNo AND ISNULL(DELETE_FLAG, 0) = 0
		)
		BEGIN
			SET @pReturnMsg = 'ERROR: Document number ' + @vDocNo + ' is already in use.';
			RETURN;
		END

		IF @curSeq IS NULL
		BEGIN
			INSERT INTO TB_M_SEQUENCE (SEQ_TYPE, SEQ_CODE, SEQ_NO, CREATED_BY, CREATED_DT, CHANGED_BY, CHANGED_DT)
			VALUES (@vSeqType, @seqPrefix, @pManualSeq, 'System', GETDATE(), 'System', GETDATE());
		END
		ELSE IF @pManualSeq > @curSeq
		BEGIN
			UPDATE TB_M_SEQUENCE
			SET SEQ_NO = @pManualSeq, CHANGED_BY = 'System', CHANGED_DT = GETDATE()
			WHERE SEQ_TYPE = @vSeqType AND SEQ_CODE = @seqPrefix;
		END

		SET @pDocNo = @vDocNo;
		RETURN;
	END

	-- Generated (Auto) - behavior lama, tidak berubah
	EXECUTE [dbo].[sp_GetNextSeqNo]
				 			 @SEQ_TYPE  = 'DOC_NO',
						 @SEQ_CODE  = @vKey,
	           @LOGIN_USER = 'System',
						 @p_seq_no = @vseq1 OUTPUT

	SET @vDocNo = dbo.fn_NumberFormat_Compose(@vKey, @vSeq1);
	IF LEN(@vDocNo) > 25
	BEGIN
		SET @pReturnMsg = 'ERROR: The document number ' + @vDocNo + ' is longer than 25 characters.';
		RETURN;
	END

	set @pDocNo = @vDocNo;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_Approval_Approve]
	@APPROVAL_ID		INT,
	@WORKFLOW_SEQ 	INT,
	@APPROVER 			VARCHAR(50),
	@REMARK					VARCHAR(255),
	@LOGIN_USER 		VARCHAR(255),
	@RETURN_MSG 		VARCHAR(MAX) OUTPUT
AS
BEGIN TRY
	SET NOCOUNT ON;

	-- Concurrency (2026-11-21): lock the approval header first. Every approve, reject and reassign
	-- of this approval takes this lock (UPDLOCK + HOLDLOCK, kept until the caller's transaction
	-- ends), so two clicks, or an approve and a reassign at the same moment, are handled one
	-- after the other and the second sees the result of the first. Before, both passed the
	-- "still pending" check below and both went through (double signature and e-mail; an approve
	-- and a reject together left the header and the steps disagreeing). The step must also be the
	-- one the approval is waiting on and the approval still in progress: a stale page could act on
	-- a later step, or on a step of an approval that was already rejected.
	DECLARE @H_STATUS CHAR(1), @H_SEQ INT;
	SELECT @H_STATUS = [APPROVAL_STATUS], @H_SEQ = [CURRENT_SEQ]
	FROM [dbo].[TB_R_APPROVAL_H] WITH (UPDLOCK, HOLDLOCK)
	WHERE [APPROVAL_ID] = @APPROVAL_ID;

	IF @H_STATUS IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Approval data not found.';
		RETURN 0;
	END

	IF @H_STATUS <> '0' OR ISNULL(@H_SEQ, -1) <> @WORKFLOW_SEQ
	BEGIN
		SET @RETURN_MSG = 'ERROR: This approval step is no longer waiting for action - it may already be done by another user. Please refresh.';
		RETURN 0;
	END

	-- only the approver of this pending step may act on it (2026-11-20): before, a
	-- call from anyone else changed no step but still moved the approval on
	IF NOT EXISTS (SELECT 1 FROM [dbo].[TB_R_APPROVAL_D]
	               WHERE [APPROVAL_ID] = @APPROVAL_ID AND [WORKFLOW_SEQ] = @WORKFLOW_SEQ
	                 AND [APPROVER] = @APPROVER AND [STATUS] = '0')
	BEGIN
		SET @RETURN_MSG = 'ERROR: This approval step is not waiting for ' + ISNULL(@APPROVER, '(empty)') + ' - it may already be done.';
		RETURN 0;
	END

	UPDATE [dbo].[TB_R_APPROVAL_D]
		SET [STATUS] = 1,
				[REMARK] = @REMARK,
				[CHANGED_BY] = @LOGIN_USER,
				[CHANGED_DT] = GETDATE()
	WHERE [APPROVAL_ID] = @APPROVAL_ID
		AND	[WORKFLOW_SEQ] = @WORKFLOW_SEQ
		AND	[APPROVER] = @APPROVER
		AND	[STATUS] = '0'

	IF @@ROWCOUNT = 0
	BEGIN
		SET @RETURN_MSG = 'ERROR: This approval step was just processed by another user. Please refresh.';
		RETURN 0;
	END

	-- Check If Last Seq
	DECLARE @MAX_SEQ INT
	SELECT @MAX_SEQ = MAX(WORKFLOW_SEQ) FROM [dbo].[TB_R_APPROVAL_D] WHERE [APPROVAL_ID] = @APPROVAL_ID

	IF (@WORKFLOW_SEQ = @MAX_SEQ)
	BEGIN
		UPDATE [dbo].[TB_R_APPROVAL_H]
			SET [APPROVAL_STATUS] = 1,
					[CHANGED_BY] = @LOGIN_USER,
					[CHANGED_DT] = GETDATE()
		WHERE [APPROVAL_ID] = @APPROVAL_ID
	END
	ELSE BEGIN
		-- Lanjut ke seq berikutnya yang benar-benar ada
		-- (urutan bisa melompat kalau ada langkah yang dilewati,
		--  mis. section tanpa Section Head)
		DECLARE @NEXT_SEQ INT
		SELECT @NEXT_SEQ = MIN(WORKFLOW_SEQ)
		FROM [dbo].[TB_R_APPROVAL_D]
		WHERE [APPROVAL_ID] = @APPROVAL_ID AND [WORKFLOW_SEQ] > @WORKFLOW_SEQ

		UPDATE [dbo].[TB_R_APPROVAL_H]
			SET [CURRENT_SEQ] = @NEXT_SEQ,
					[CHANGED_BY] = @LOGIN_USER,
					[CHANGED_DT] = GETDATE()
		WHERE [APPROVAL_ID] = @APPROVAL_ID
	END

	SET @RETURN_MSG = 'Successfully Approve Data'
	RETURN 1;

END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_Approval_GetDetail]
	@APPROVAL_ID	INT
AS
BEGIN

	DECLARE @QUERY VARCHAR(MAX)

	SET @QUERY = 'SELECT
									A.APPROVAL_DETAIL_ID,
									A.APPROVAL_ID,
									A.WORKFLOW_SEQ,
									A.APPROVER,
									U.FULL_NAME AS APPROVER_NAME,
									P.POSITION_NAME AS APPROVER_POSITION,
									A.STATUS,
									S.SYSTEM_VALUE AS STATUS_DESC,
									A.REMARK,
									A.LABEL,
									U.FILE_PATH,
									A.CREATED_DT,
									A.CREATED_BY,
									A.CHANGED_DT,
									A.CHANGED_BY,
									H.MENU_ID,
									H.TRANSACTION_ID,
									H.APPROVAL_DATE,
									H.CURRENT_SEQ,
									D.DOCUMENT_CODE,
									D.DOCUMENT_TRANSACTION_NAME
								FROM [dbo].[TB_R_APPROVAL_D] A
								JOIN [dbo].[TB_M_USER] U ON A.APPROVER = U.USERNAME
								LEFT JOIN (SELECT USERNAME, MAX(POSITION_ID) POSITION_ID FROM [dbo].[TB_M_USER_POS] GROUP BY USERNAME) UP ON U.USERNAME = UP.USERNAME
								LEFT JOIN [dbo].[TB_M_POSITION] P ON UP.POSITION_ID = P.POSITION_ID
								LEFT JOIN [dbo].[TB_M_SYSTEM] S ON A.STATUS = S.SYSTEM_CODE AND S.SYSTEM_TYPE = ''APPROVAL_STATUS''
								LEFT JOIN [dbo].[TB_R_APPROVAL_H] H ON H.APPROVAL_ID = A.APPROVAL_ID
								LEFT JOIN [dbo].[TB_R_DOCUMENT] D ON D.DOCUMENT_TRANSACTION_ID = H.TRANSACTION_ID
								WHERE 1 = 1 '

	IF @APPROVAL_ID IS NOT NULL
	BEGIN
		SET @QUERY += ' AND A.APPROVAL_ID LIKE ''' + REPLACE(@APPROVAL_ID , '*', '%') + ''' '
	END

	SET @QUERY += ' ORDER BY A.WORKFLOW_SEQ ASC'

	EXEC(@QUERY)

END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_Approval_GetHistoryDetail]
	@APPROVAL_ID INT,
	@MENU_ID VARCHAR(50),
	@TRANSACTION_ID INT
AS
BEGIN

	DECLARE @QUERY VARCHAR(MAX)

	SET @QUERY = 'SELECT
									A.APPROVAL_DETAIL_ID,
									A.APPROVAL_ID,
									A.WORKFLOW_SEQ,
									A.APPROVER,
									U.FULL_NAME AS APPROVER_NAME,
									P.POSITION_NAME AS APPROVER_POSITION,
									A.STATUS,
									S.SYSTEM_VALUE AS STATUS_DESC,
									A.REMARK,
									A.LABEL,
									U.FILE_PATH,
									A.CREATED_DT,
									A.CREATED_BY,
									A.CHANGED_DT,
									A.CHANGED_BY,
									H.MENU_ID,
									H.TRANSACTION_ID,
									H.APPROVAL_DATE,
									H.CURRENT_SEQ,
									D.DOCUMENT_CODE,
									D.DOCUMENT_TRANSACTION_NAME
								FROM [dbo].[TB_R_APPROVAL_D] A
								JOIN [dbo].[TB_M_USER] U ON A.APPROVER = U.USERNAME
								LEFT JOIN (SELECT USERNAME, MAX(POSITION_ID) POSITION_ID FROM [dbo].[TB_M_USER_POS] GROUP BY USERNAME) UP ON U.USERNAME = UP.USERNAME
								LEFT JOIN [dbo].[TB_M_POSITION] P ON UP.POSITION_ID = P.POSITION_ID
								LEFT JOIN [dbo].[TB_M_SYSTEM] S ON A.STATUS = S.SYSTEM_CODE AND S.SYSTEM_TYPE = ''APPROVAL_STATUS''
								LEFT JOIN [dbo].[TB_R_APPROVAL_H] H ON H.APPROVAL_ID = A.APPROVAL_ID
								LEFT JOIN [dbo].[TB_R_DOCUMENT] D ON D.DOCUMENT_TRANSACTION_ID = H.TRANSACTION_ID
								WHERE 1 = 1 '

	IF @APPROVAL_ID IS NOT NULL
	BEGIN
		SET @QUERY += ' AND A.APPROVAL_ID LIKE ''' + REPLACE(@APPROVAL_ID , '*', '%') + ''' '
	END

	IF @MENU_ID IS NOT NULL
	BEGIN
		SET @QUERY += ' AND H.MENU_ID LIKE ''' + REPLACE(@MENU_ID , '*', '%') + ''' '
	END

	IF @TRANSACTION_ID IS NOT NULL
	BEGIN
		SET @QUERY += ' AND H.TRANSACTION_ID LIKE ''' + REPLACE(@TRANSACTION_ID , '*', '%') + ''' '
	END

	SET @QUERY += ' ORDER BY A.CHANGED_DT ASC'

	EXEC(@QUERY)

END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_Approval_GetPendingByApprover]
    @APPROVER VARCHAR(255)
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        A.APPROVAL_DETAIL_ID,
        A.APPROVAL_ID,
        A.WORKFLOW_SEQ,
        A.APPROVER,
        U.FULL_NAME AS APPROVER_NAME,
        P.POSITION_NAME AS APPROVER_POSITION,
        A.STATUS,
        S.SYSTEM_VALUE AS STATUS_DESC,
        A.REMARK,
        A.LABEL,
        U.FILE_PATH,
        A.CREATED_DT,
        A.CREATED_BY,
        A.CHANGED_DT,
        A.CHANGED_BY,
        H.MENU_ID,
        H.TRANSACTION_ID,
        H.APPROVAL_DATE,
        H.CURRENT_SEQ,
        D.DOCUMENT_CODE,
        D.DOCUMENT_TRANSACTION_NAME
    FROM [dbo].[TB_R_APPROVAL_D] A
    JOIN [dbo].[TB_M_USER] U ON A.APPROVER = U.USERNAME
    LEFT JOIN (SELECT USERNAME, MAX(POSITION_ID) POSITION_ID FROM [dbo].[TB_M_USER_POS] GROUP BY USERNAME) UP ON U.USERNAME = UP.USERNAME
    LEFT JOIN [dbo].[TB_M_POSITION] P ON UP.POSITION_ID = P.POSITION_ID
    LEFT JOIN [dbo].[TB_M_SYSTEM] S ON A.STATUS = S.SYSTEM_CODE AND S.SYSTEM_TYPE = 'APPROVAL_STATUS'
    LEFT JOIN [dbo].[TB_R_APPROVAL_H] H ON H.APPROVAL_ID = A.APPROVAL_ID
    LEFT JOIN [dbo].[TB_R_DOCUMENT] D ON D.DOCUMENT_TRANSACTION_ID = H.TRANSACTION_ID
    WHERE A.APPROVER = @APPROVER
      AND A.STATUS = '0'
    ORDER BY A.APPROVAL_ID, A.WORKFLOW_SEQ;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_Approval_Reject]
	@APPROVAL_ID		INT,
	@WORKFLOW_SEQ 	INT,
	@APPROVER 			VARCHAR(50),
	@REMARK					VARCHAR(255),
	@LOGIN_USER 		VARCHAR(255),
	@RETURN_MSG 		VARCHAR(MAX) OUTPUT
AS
BEGIN TRY
	SET NOCOUNT ON;

	-- Concurrency (2026-11-21): lock the approval header first - see sp_Approval_Approve. Approve,
	-- reject and reassign of one approval now run one after the other, and only on the step the
	-- approval is waiting on while it is still in progress.
	DECLARE @H_STATUS CHAR(1), @H_SEQ INT;
	SELECT @H_STATUS = [APPROVAL_STATUS], @H_SEQ = [CURRENT_SEQ]
	FROM [dbo].[TB_R_APPROVAL_H] WITH (UPDLOCK, HOLDLOCK)
	WHERE [APPROVAL_ID] = @APPROVAL_ID;

	IF @H_STATUS IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Approval data not found.';
		RETURN 0;
	END

	IF @H_STATUS <> '0' OR ISNULL(@H_SEQ, -1) <> @WORKFLOW_SEQ
	BEGIN
		SET @RETURN_MSG = 'ERROR: This approval step is no longer waiting for action - it may already be done by another user. Please refresh.';
		RETURN 0;
	END

	-- only the approver of this pending step may act on it (2026-11-20): before, a
	-- call from anyone else changed no step but still moved the approval on
	IF NOT EXISTS (SELECT 1 FROM [dbo].[TB_R_APPROVAL_D]
	               WHERE [APPROVAL_ID] = @APPROVAL_ID AND [WORKFLOW_SEQ] = @WORKFLOW_SEQ
	                 AND [APPROVER] = @APPROVER AND [STATUS] = '0')
	BEGIN
		SET @RETURN_MSG = 'ERROR: This approval step is not waiting for ' + ISNULL(@APPROVER, '(empty)') + ' - it may already be done.';
		RETURN 0;
	END

	UPDATE [dbo].[TB_R_APPROVAL_D]
		SET [STATUS] = 2,
				[REMARK] = @REMARK,
				[CHANGED_BY] = @LOGIN_USER,
				[CHANGED_DT] = GETDATE()
	WHERE [APPROVAL_ID] = @APPROVAL_ID
		AND	[WORKFLOW_SEQ] = @WORKFLOW_SEQ
		AND	[APPROVER] = @APPROVER
		AND	[STATUS] = '0'

	IF @@ROWCOUNT = 0
	BEGIN
		SET @RETURN_MSG = 'ERROR: This approval step was just processed by another user. Please refresh.';
		RETURN 0;
	END

	UPDATE [dbo].[TB_R_APPROVAL_H]
		SET [APPROVAL_STATUS] = 2,
				[CHANGED_BY] = @LOGIN_USER,
				[CHANGED_DT] = GETDATE()
	WHERE [APPROVAL_ID] = @APPROVAL_ID
	
	SET @RETURN_MSG = 'Successfully Reject Data'
	RETURN 1;	
	
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_CopyRequest_Search]
	@REQUEST_NO      VARCHAR(50) = NULL,
	@STATUS          CHAR(1) = NULL,
	@USERNAME        VARCHAR(255) = NULL,
	@PageNumber      INT = NULL,
	@PageSize        INT = NULL
AS
BEGIN
	SET NOCOUNT ON;

	-- Tim QMS (role DOC-CONTROL, lihat fn_User_IsDocumentControl) harus bisa
	-- lihat & approve request dari SEMUA department, bukan cuma department
	-- sendiri - kalau tidak, mereka tidak akan pernah lihat request yang perlu
	-- di-approve dari department lain (bug ditemukan 2026-08-11: qad23/QPD
	-- tidak melihat request dari department IT sama sekali). Pola sama persis
	-- sp_P4DMaintenance_Search. Requester biasa (bukan QMS) tetap dibatasi
	-- cuma lihat request department-nya sendiri.
	DECLARE @IsQms INT = 0;
	-- Document Control = role DOC-CONTROL or DMS-ADMIN (2026-11-17, was the department flag per division).
	SET @IsQms = CAST(dbo.fn_User_IsDocumentControl(@USERNAME) AS INT);

	-- Role Admin (DMS-ADMIN) selalu punya akses lintas department/division
	-- penuh di sini juga, terlepas dari department/division akun itu sendiri -
	-- pola sama dengan sp_P4DMaintenance_Search (request Hendra 2026-08-17).
	IF EXISTS (SELECT 1 FROM TB_M_USER WHERE USERNAME = @USERNAME AND ROLE_ID = 'DMS-ADMIN')
	BEGIN
		SET @IsQms = 1;
	END

	;WITH data AS
	(
		SELECT
			ROW_NUMBER() OVER (ORDER BY H.REQUEST_ID DESC) as RowNumber,
			H.REQUEST_ID,
			H.REQUEST_NO,
			H.DIVISION,
			ISNULL(H.DIVISION_NAME, DIV.DIVISION_NAME) AS DIVISION_NAME,
			H.DEPARTMENT_ID,
			ISNULL(H.DEPARTMENT_CODE, DEP.DEPARTMENT_CODE) AS DEPARTMENT_CODE,
			ISNULL(H.DEPARTMENT_NAME, DEP.DEPARTMENT_NAME) AS DEPARTMENT_NAME,
			H.SECTION_CODE,
			ISNULL(H.SECTION_NAME, SEC.SECTION_NAME) AS SECTION_NAME,
			H.REQUEST_DATE,
			H.DOC_CATEGORY,
			H.STATUS,
			SYS.SYSTEM_VALUE AS STATUS_DISPLAY,
			H.REQUESTED_BY,
			H.SUBMITTED_BY,
			H.SUBMITTED_DT,
			H.REMARK,
			H.APPROVED_BY,
			H.APPROVED_DT,
			H.APPROVAL_REMARK,
			(SELECT COUNT(*) FROM TB_R_COPY_REQUEST_D D WHERE D.REQUEST_ID = H.REQUEST_ID AND D.DELETE_FLAG = 0) AS DETAIL_COUNT,
			-- Progres cetak fisik (PrintTrack) - dipakai kolom "Print" di grid
			-- web, supaya QMS/requester lihat berapa dari dokumen yang di-Approve
			-- sudah benar-benar dicetak tanpa buka panel detail dulu (request
			-- Hendra 2026-08-15).
			(SELECT COUNT(*) FROM TB_R_COPY_REQUEST_D D WHERE D.REQUEST_ID = H.REQUEST_ID AND D.DELETE_FLAG = 0 AND D.PRINT_STATUS = '1') AS PRINTED_COUNT,
			(SELECT ISNULL(SUM(L.TOTAL_SHEETS), 0) FROM TB_R_COPY_REQUEST_PRINT_LOG L
				INNER JOIN TB_R_COPY_REQUEST_D D2 ON D2.REQUEST_DETAIL_ID = L.REQUEST_DETAIL_ID
				WHERE D2.REQUEST_ID = H.REQUEST_ID AND L.PRINT_STATUS = 'Success') AS PRINTED_SHEETS,
			H.CREATED_BY,
			H.CREATED_DT,
			H.CHANGED_BY,
			H.CHANGED_DT
		FROM [dbo].[TB_R_COPY_REQUEST_H] H
		LEFT JOIN [dbo].[TB_M_SYSTEM] SYS ON SYS.SYSTEM_TYPE = 'COPY_REQUEST_STATUS' AND SYS.SYSTEM_CODE = H.STATUS
		LEFT JOIN [dbo].[TB_M_DIVISION] DIV ON DIV.DIVISION_CODE = H.DIVISION
		LEFT JOIN [dbo].[TB_M_DEPARTMENT] DEP ON DEP.DEPARTMENT_ID = H.DEPARTMENT_ID
		-- SECTION_CODE sendirian bukan unique - hanya unik per department (lihat
		-- TB_M_SECTION.DEPARTMENT_CODE) - tanpa syarat department di sini, join-nya
		-- fan-out ke SEMUA section dengan kode sama di department lain juga.
		LEFT JOIN [dbo].[TB_M_SECTION] SEC ON SEC.SECTION_CODE = H.SECTION_CODE AND SEC.DEPARTMENT_CODE = DEP.DEPARTMENT_CODE
		WHERE H.DELETE_FLAG = 0
		AND (@REQUEST_NO IS NULL OR H.REQUEST_NO LIKE '%' + @REQUEST_NO + '%')
		AND (@STATUS IS NULL OR H.STATUS = @STATUS)
		AND (
			@IsQms = 1
			OR @USERNAME IS NULL
			OR H.DEPARTMENT_ID IN (SELECT DEPARTMENT_ID FROM TB_M_USER_POS WHERE USERNAME = @USERNAME)
		)
	)
	SELECT * FROM data
	WHERE (@PageSize IS NULL OR @PageNumber IS NULL)
	OR (RowNumber > (@PageSize * (@PageNumber - 1)) AND RowNumber <= (@PageSize + (@PageSize * (@PageNumber - 1))))
	ORDER BY RowNumber;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_Dashboard_DistributedDocumentCount]
	@USERNAME 				VARCHAR(255)
AS
BEGIN  

	DECLARE @QUERY VARCHAR(MAX)
	DECLARE @DIVISION_COUNT INT
	DECLARE @DIVISION_IAD_COUNT INT
	DECLARE @DEPARTMENT_COUNT INT
	
	-- Document Control = role DOC-CONTROL or DMS-ADMIN (2026-11-17, was the department flag per division).
	SET @DIVISION_IAD_COUNT = CAST(dbo.fn_User_IsDocumentControl(@USERNAME) AS INT);
	
	SET @QUERY = 'WITH data AS 
								(
									SELECT 
									COUNT(*) AS COUNT
									FROM [dbo].[TB_R_CTRL_DOCUMENT] S
									WHERE 1 = 1
									AND ISNULL(S.DELETE_FLAG, 0) = 0 
									AND S.OPERATION_TYPE = 1
									AND S.STATUS IN (4,5) '
									
									IF @USERNAME IS NOT NULL AND @DIVISION_IAD_COUNT = 0
										BEGIN										
										SELECT @DIVISION_COUNT = COUNT(DIVISION) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;
										
										IF @DIVISION_COUNT > 0
										BEGIN
											SET @QUERY += ' AND S.DIVISION IN (SELECT DIVISION FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''') '
										END
									END
									
									IF @USERNAME IS NOT NULL AND @DIVISION_IAD_COUNT = 0
										BEGIN
										SELECT @DEPARTMENT_COUNT = COUNT(DEPARTMENT_ID) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;
										
										IF @DEPARTMENT_COUNT > 0
										BEGIN
											SET @QUERY += ' AND S.DEPARTMENT_ID IN (SELECT DEPARTMENT_ID FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''') '
										END
									END
									
	SET @QUERY += '
								)
								SELECT * FROM data
								WHERE 1 = 1 '
									
	EXEC(@QUERY)
	
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_Dashboard_SearchDistributedDepartmentCount]
	@USERNAME 				VARCHAR(255)
AS
BEGIN  

	DECLARE @QUERY VARCHAR(MAX)
	DECLARE @DIVISION_COUNT INT
	DECLARE @DIVISION_IAD_COUNT INT
	DECLARE @DEPARTMENT_COUNT INT
	
	-- Document Control = role DOC-CONTROL or DMS-ADMIN (2026-11-17, was the department flag per division).
	SET @DIVISION_IAD_COUNT = CAST(dbo.fn_User_IsDocumentControl(@USERNAME) AS INT);
	
	SET @QUERY = 'WITH data AS 
								(
									SELECT 
										D.DEPARTMENT_CODE,
										COUNT(D.DEPARTMENT_CODE) AS DEPARTMENT_COUNT
									FROM [dbo].[TB_R_CTRL_DOCUMENT] S
									JOIN TB_M_DEPARTMENT D
										ON D.DEPARTMENT_ID = S.DEPARTMENT_ID
									WHERE 1 = 1
									AND ISNULL(S.DELETE_FLAG, 0) = 0 
									AND S.OPERATION_TYPE = 1
									AND S.STATUS IN (4,5) '
									
									IF @USERNAME IS NOT NULL AND @DIVISION_IAD_COUNT = 0
										BEGIN										
										SELECT @DIVISION_COUNT = COUNT(DIVISION) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;
										
										IF @DIVISION_COUNT > 0
										BEGIN
											SET @QUERY += ' AND S.DIVISION IN (SELECT DIVISION FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''') '
										END
									END
									
									IF @USERNAME IS NOT NULL AND @DIVISION_IAD_COUNT = 0
										BEGIN
										SELECT @DEPARTMENT_COUNT = COUNT(DEPARTMENT_ID) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;
										
										IF @DEPARTMENT_COUNT > 0
										BEGIN
											SET @QUERY += ' AND S.DEPARTMENT_ID IN (SELECT DEPARTMENT_ID FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''') '
										END
									END
									
	SET @QUERY += ' GROUP BY D.DEPARTMENT_CODE
								)
								SELECT * FROM data
								WHERE 1 = 1 '
									
	EXEC(@QUERY)
	
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_Dashboard_SearchDistributedDivisionCount]
	@USERNAME 				VARCHAR(255)
AS
BEGIN  

	DECLARE @QUERY VARCHAR(MAX)
	DECLARE @DIVISION_COUNT INT
	DECLARE @DIVISION_IAD_COUNT INT
	DECLARE @DEPARTMENT_COUNT INT
	
	-- Document Control = role DOC-CONTROL or DMS-ADMIN (2026-11-17, was the department flag per division).
	SET @DIVISION_IAD_COUNT = CAST(dbo.fn_User_IsDocumentControl(@USERNAME) AS INT);
	
	SET @QUERY = 'WITH data AS 
								(
									SELECT 
										S.DIVISION DIVISION,
										COUNT(DIVISION) AS DIVISION_COUNT
									FROM [dbo].[TB_R_CTRL_DOCUMENT] S
									WHERE 1 = 1
									AND ISNULL(S.DELETE_FLAG, 0) = 0 
									AND S.OPERATION_TYPE = 1
									AND S.STATUS IN (4,5) '
									
									IF @USERNAME IS NOT NULL AND @DIVISION_IAD_COUNT = 0
										BEGIN										
										SELECT @DIVISION_COUNT = COUNT(DIVISION) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;
										
										IF @DIVISION_COUNT > 0
										BEGIN
											SET @QUERY += ' AND S.DIVISION IN (SELECT DIVISION FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''') '
										END
									END
									
									IF @USERNAME IS NOT NULL AND @DIVISION_IAD_COUNT = 0
										BEGIN
										SELECT @DEPARTMENT_COUNT = COUNT(DEPARTMENT_ID) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;
										
										IF @DEPARTMENT_COUNT > 0
										BEGIN
											SET @QUERY += ' AND S.DEPARTMENT_ID IN (SELECT DEPARTMENT_ID FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''') '
										END
									END
									
	SET @QUERY += ' GROUP BY S.DIVISION
								)
								SELECT * FROM data
								WHERE 1 = 1 '
									
	EXEC(@QUERY)
	
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- "Needs Action" counts in Document Control that come from other menus (2026-11-15):
--   REGISTRATION_WAITING  - Document Registration requested or being checked (status 0, 1)
--   DISTRIBUTION_NOT_SENT - registration accepted / partially sent with a department still
--                           ticked but not sent (status 2, 6)
--   PRINT_REQUEST_WAITING - Print Request waiting for approval (status 1)
-- The counts taken from the document register itself (waiting acknowledgment, obsolete
-- copies, review due) are computed in the page from the grid rows.
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentControlDashboard_ActionItems]
AS
BEGIN
	SET NOCOUNT ON;

	SELECT
		(SELECT COUNT(*) FROM [dbo].[TB_R_CTRL_DOCUMENT] S
		 WHERE S.OPERATION_TYPE = 1 AND ISNULL(S.DELETE_FLAG, 0) = 0 AND S.[STATUS] IN ('0', '1')) AS REGISTRATION_WAITING,
		(SELECT COUNT(*) FROM [dbo].[TB_R_CTRL_DOCUMENT] S
		 WHERE S.OPERATION_TYPE = 1 AND ISNULL(S.DELETE_FLAG, 0) = 0 AND S.[STATUS] IN ('2', '6')
		   AND EXISTS (SELECT 1 FROM [dbo].[TB_R_DOCUMENT_DISTRIBUTION] DD
		               WHERE DD.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID AND DD.[STATUS] = 0)) AS DISTRIBUTION_NOT_SENT,
		(SELECT COUNT(*) FROM [dbo].[TB_R_COPY_REQUEST_H] H
		 WHERE ISNULL(H.DELETE_FLAG, 0) = 0 AND H.[STATUS] = '1') AS PRINT_REQUEST_WAITING;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- Rewrite (2026-08-28, request Hendra): DocumentControlDashboard is the read-only
-- master document register. It used to be powered by sp_P4DMaintenance_Search, which
-- drives off TB_R_CTRL_DOCUMENT (the P4D distribution-registration table) - so a
-- document only showed up here AFTER someone manually "Add"-ed it into P4D
-- Maintenance. Legacy Document Import never creates a TB_R_CTRL_DOCUMENT row, so
-- imported master documents (already-effective in real life) were invisible on this
-- "master list" entirely - the bug Hendra flagged.
--
-- Now driven directly off TB_R_DOCUMENT (DOC) with TB_R_CTRL_DOCUMENT (S) as an
-- OPTIONAL left join (only for the P4D-specific columns: DOCUMENT_CTRL_ID,
-- registration STATUS/STATUS_VAL, LOCATION, REMARKS, OPERATION_TYPE) - a document
-- appears here as soon as it's Approved/Published regardless of P4D registration.
-- Grid key changes from DOCUMENT_CTRL_ID (nullable now) to DOCUMENT_TRANSACTION_ID
-- (always present, one row per TB_R_DOCUMENT revision) - see _GridView.cshtml.
--
-- @DOCUMENT_STATUS filters TB_R_DOCUMENT.STATUS (comma list, same pattern as the old
-- @STATUS param elsewhere). Defaults to '1,5' (Approved/Published) when not passed -
-- that is what "master document" means here: excludes Waiting Approval/Rejected/
-- Deleted/Obsolete/Waiting Acknowledgment rows, which belong to the in-flight
-- Document Maintenance grid or the History popup, not the master register.
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentControlDashboard_Search]
	@DOCUMENT_TRANSACTION_ID	INT				= NULL,
	@DOCUMENT_CODE				VARCHAR(255)	= NULL,
	@DOCUMENT_NAME				VARCHAR(255)	= NULL,
	@DIVISION					VARCHAR(50)		= NULL,
	@DEPARTMENT_ID				INT				= NULL,
	@YEAR						VARCHAR(4)		= NULL,
	@DOCUMENT_STATUS			VARCHAR(50)		= NULL,
	@PageNumber					INT				= NULL,
	@PageSize					INT				= NULL
AS
BEGIN

	DECLARE @QUERY VARCHAR(MAX)
	DECLARE @DOC_STATUS_FILTER VARCHAR(50) = ISNULL(@DOCUMENT_STATUS, '1,5')

	SET @DOC_STATUS_FILTER = REPLACE(@DOC_STATUS_FILTER, ' ', '')
	SET @DOC_STATUS_FILTER = '''' + REPLACE(@DOC_STATUS_FILTER, ',', ''',''') + ''''

	SET @QUERY = 'WITH data AS
								(
									SELECT
										ROW_NUMBER() OVER (ORDER BY DOC.CHANGED_DT DESC) as RowNumber,
										S.DOCUMENT_CTRL_ID,
										DOC.DOCUMENT_TRANSACTION_ID,
										DOC.DOCUMENT_CODE,
										DOC.DOCUMENT_TRANSACTION_NAME AS DOCUMENT_NAME,
										ISNULL(B.SYSTEM_VALUE, '''') DOCUMENT_TYPE,
										DOC.PROCESS_CODE PROCESS_CODE,
										DOC.COMPANY_CODE COMPANY_CODE,
										DOC.SECTION_CODE SECTION_CODE,
										ISNULL(DOC.ITEM_CHANGED, '''') ITEM_CHANGED,
										ISNULL(DOC.REASON, '''') REASON,
										ISNULL(DOC.EXTERNAL_FLAG, '''') EXTERNAL_FLAG,
										ISNULL(DOC.REFERENCE_NO, '''') REFERENCE_NO,
										ISNULL(DOC.SOURCE, '''') SOURCE,
										CAST(DOC.DOCUMENT_DATE as date) DOCUMENT_DATE,
										ISNULL(DOC.FILE_PATH, '''') FILE_PATH,
										S.STATUS,
										ISNULL(A.SYSTEM_VALUE, '''') STATUS_VAL,
										ISNULL(DOC.REVISION, 0) REVISION,
										DOC.APPROVAL_ID APPROVAL_ID,
										ISNULL(DOC.DELETE_FLAG, 0) DELETE_FLAG,
										DOC.DIVISION DIVISION,
										ISNULL(DOC.DIVISION_NAME, DSYS.DIVISION_NAME) AS DIVISION_NAME,
										DOC.DEPARTMENT AS DEPARTMENT_ID,
										ISNULL(DOC.DEPARTMENT_CODE, D.DEPARTMENT_CODE) AS DEPARTMENT_CODE,
										'''' DISTRIBUTION,
										ISNULL(DOC.DEPARTMENT_NAME, D.DEPARTMENT_NAME) AS DEPARTMENT_NAME,
										DOC.CLASSIFIED,
										CLSYS.SYSTEM_VALUE AS CLASSIFIED_VAL,
										CAST(YEAR(DOC.DOCUMENT_DATE) as varchar(4)) DOCUMENT_YEAR,
										DOC.NEXT_REVIEW_DATE,
										S.LOCATION LOCATION,
										'''' IS_APPROVED,
										S.REMARKS REMARKS,
										'''' ACTION,
										S.OPERATION_TYPE,
										ISNULL(OSYS.SYSTEM_VALUE, '''') AS OPERATION_TYPE_VAL,
										(SELECT TOP 1 1 FROM TB_R_DOCUMENT_LOG WHERE DOCUMENT_TRANSACTION_ID = DOC.DOCUMENT_TRANSACTION_ID AND LOG_TYPE = ''4'') as PUBLISH_FLAG,
										MDOC.DOCUMENT_CODE AS CATEGORY_CODE,
										MDOC.DOCUMENT_NAME AS CATEGORY_NAME,
										DOC.STATUS AS DOC_STATUS,
										ISNULL(DOCSTAT.SYSTEM_VALUE, '''') AS DOC_STATUS_VAL,
										ISNULL(OWNERUSER.FULL_NAME, DOC.DOCUMENT_CREATOR) AS OWNER_FULL_NAME,
										(SELECT COUNT(*) FROM TB_R_DOCUMENT_DISTRIBUTION DD WHERE DD.DOCUMENT_TRANSACTION_ID = DOC.DOCUMENT_TRANSACTION_ID AND DD.STATUS = 1) AS ACK_TOTAL,
										(SELECT COUNT(*) FROM TB_R_DOCUMENT_DISTRIBUTION DD WHERE DD.DOCUMENT_TRANSACTION_ID = DOC.DOCUMENT_TRANSACTION_ID AND DD.STATUS = 1
											AND EXISTS (
												SELECT 1 FROM TB_R_PUBLISH_HISTORY PH
												JOIN TB_R_CTRL_DOCUMENT CT ON CT.DOCUMENT_CTRL_ID = PH.DOCUMENT_CTRL_ID
												WHERE CT.DOCUMENT_TRANSACTION_ID = DD.DOCUMENT_TRANSACTION_ID
												AND PH.DEPARTMENT_ID = DD.DEPARTMENT_ID
											)
										) AS ACK_DONE,
										(SELECT COUNT(DISTINCT DEP.DIVISION) FROM TB_R_DOCUMENT_DISTRIBUTION DD
											JOIN TB_M_DEPARTMENT DEP ON DEP.DEPARTMENT_ID = DD.DEPARTMENT_ID
											WHERE DD.DOCUMENT_TRANSACTION_ID = DOC.DOCUMENT_TRANSACTION_ID AND DD.STATUS = 1
										) AS DIVISION_COUNT,
										(SELECT COUNT(*) FROM TB_R_DOCUMENT_DISTRIBUTION DD
											WHERE DD.DOCUMENT_TRANSACTION_ID = DOC.DOCUMENT_TRANSACTION_ID AND DD.STATUS = 0
										) AS PENDING_DISTRIBUTION_COUNT,
										-- Controlled copies of a superseded revision of this document still in
										-- circulation: to withdraw (2026-11-15, "Needs Action").
										(SELECT COUNT(*) FROM TB_R_DOCUMENT_EXPORT EX
											WHERE EX.DOCUMENT_CODE IN (SELECT LIN.CODE FROM dbo.fn_Document_CodeLineage(DOC.DOCUMENT_CODE) LIN) AND EX.PURPOSE = ''CONTROLLED'' AND EX.WITHDRAWN_DT IS NULL
											AND NOT EXISTS (SELECT 1 FROM TB_R_DOCUMENT X WHERE X.DOCUMENT_TRANSACTION_ID = EX.DOCUMENT_TRANSACTION_ID)
										) AS OPEN_OBSOLETE_COPIES,
										DOC.CREATED_BY,
										DOC.CREATED_DT,
										DOC.CHANGED_BY,
										DOC.CHANGED_DT,
										DOC.FOLDER_ID,
										FOLD.FOLDER_NAME
									FROM [dbo].[TB_R_DOCUMENT] DOC
									LEFT JOIN [dbo].[TB_R_CTRL_DOCUMENT] S
										ON S.DOCUMENT_TRANSACTION_ID = DOC.DOCUMENT_TRANSACTION_ID
											AND S.OPERATION_TYPE = 1
											AND ISNULL(S.DELETE_FLAG, 0) = 0
									LEFT JOIN TB_M_SYSTEM A
										ON A.SYSTEM_TYPE = ''DOC_CTRL_STATUS''
											AND A.SYSTEM_CODE = S.STATUS
									LEFT JOIN TB_M_SYSTEM B
										ON B.SYSTEM_TYPE = ''DOCUMENT_TYPE''
											AND B.SYSTEM_CODE = DOC.DOCUMENT_TYPE
									LEFT JOIN TB_M_SYSTEM OSYS
										ON OSYS.SYSTEM_TYPE = ''OPERATION_TYPE''
											AND OSYS.SYSTEM_CODE = S.OPERATION_TYPE
									LEFT JOIN TB_M_DEPARTMENT D
										ON D.DEPARTMENT_ID = DOC.DEPARTMENT
									LEFT JOIN TB_M_DIVISION DSYS
										ON DSYS.DIVISION_CODE = DOC.DIVISION
									JOIN TB_M_SYSTEM CLSYS
										ON CLSYS.SYSTEM_TYPE = ''CLASSIFIED''
											AND CLSYS.SYSTEM_CODE = ISNULL(DOC.CLASSIFIED, ''0'')
									LEFT JOIN TB_M_DOCUMENT MDOC
										ON MDOC.DOCUMENT_ID = DOC.DOCUMENT_ID
									LEFT JOIN TB_M_SYSTEM DOCSTAT
										ON DOCSTAT.SYSTEM_TYPE = ''DOC_STATUS''
											AND DOCSTAT.SYSTEM_CODE = DOC.STATUS
									LEFT JOIN TB_M_USER OWNERUSER
										ON OWNERUSER.USERNAME = DOC.DOCUMENT_CREATOR
									LEFT JOIN TB_M_DOCUMENT_FOLDER FOLD
										ON FOLD.FOLDER_ID = DOC.FOLDER_ID
									WHERE ISNULL(DOC.DELETE_FLAG, 0) = 0
									AND DOC.STATUS IN (' + @DOC_STATUS_FILTER + ')'

	IF @DEPARTMENT_ID IS NOT NULL
	BEGIN
		SET @QUERY += ' AND DOC.DEPARTMENT = ' + CAST(@DEPARTMENT_ID AS VARCHAR)
	END

	IF @DIVISION IS NOT NULL
	BEGIN
		SET @QUERY += ' AND DOC.DIVISION LIKE ''' + REPLACE(@DIVISION, '*', '%') + ''' '
	END

	IF @DOCUMENT_TRANSACTION_ID IS NOT NULL
	BEGIN
		SET @QUERY += ' AND DOC.DOCUMENT_TRANSACTION_ID = ' + CAST(@DOCUMENT_TRANSACTION_ID AS VARCHAR)
	END

	IF @DOCUMENT_CODE IS NOT NULL
	BEGIN
		SET @QUERY += ' AND DOC.DOCUMENT_CODE LIKE ''' + REPLACE(@DOCUMENT_CODE, '*', '%') + ''' '
	END

	IF @DOCUMENT_NAME IS NOT NULL
	BEGIN
		SET @QUERY += ' AND DOC.DOCUMENT_TRANSACTION_NAME LIKE ''' + REPLACE(@DOCUMENT_NAME, '*', '%') + ''' '
	END

	IF @YEAR IS NOT NULL
	BEGIN
		SET @QUERY += ' AND YEAR(DOC.DOCUMENT_DATE) = ''' + REPLACE(@YEAR, '*', '') + ''' '
	END

	SET @QUERY += '
								)
								SELECT * FROM data
								WHERE 1 = 1 '

	IF (@PageSize IS NOT NULL AND @PageSize > 0) AND @PageNumber IS NOT NULL
	BEGIN
		SET @QUERY += ' AND RowNumber > ' + CAST((@PageSize * (@PageNumber - 1)) AS VARCHAR) + ' AND RowNumber <= ' + CAST(@PageSize + (@PageSize * (@PageNumber - 1)) AS VARCHAR)
	END

	EXEC(@QUERY)

END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- Preview (read-only, tidak mengubah TB_M_SEQUENCE) untuk mode "Manual" di
-- form Add Document Preparation - membangun prefix nomor dokumen (mis.
-- "ITD/SOP-APP-02") persis dengan logika sp_generate_doc_no, supaya user
-- tahu format yang harus diikuti sebelum mengetik 3 digit angkanya sendiri.
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaintenance_GetManualNoPrefix]
	@LEVEL_CODE int,
	@DIVISION varchar(255),
	@DEPARTMENT_ID int,
	@SECTION_CODE varchar(50),
	@DOCUMENT_ID varchar(255),
	@PROCESS_CODE varchar(50),
	@COMPANY_CODE varchar(50),
	@DOCUMENT_DATE datetime
AS
BEGIN
	-- the same prefix as sp_generate_doc_no, from the number format of the level
	-- (dbo.fn_DocumentNumber_Prefix). NULL = a part the format needs is not filled in yet.
	DECLARE @DEPARTMENT_CODE VARCHAR(50), @DOC_CODE VARCHAR(50);

	SET @DEPARTMENT_CODE = (SELECT DEPARTMENT_CODE FROM TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @DEPARTMENT_ID);
	SET @DOC_CODE = (SELECT DOCUMENT_CODE FROM TB_M_DOCUMENT WHERE DOCUMENT_ID = @DOCUMENT_ID);

	SELECT dbo.fn_DocumentNumber_Prefix(@LEVEL_CODE, @COMPANY_CODE, @DOC_CODE,
		@PROCESS_CODE, @DIVISION, @DEPARTMENT_CODE, @SECTION_CODE, @DOCUMENT_DATE) AS PREFIX;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- ============================================================
-- Part 2: New SP for inserting legacy revision-history rows directly into
-- TB_R_DOCUMENT_HISTORY (no matching active TB_R_DOCUMENT row/transaction ever
-- existed for these - they're historical revisions carried over from the paper
-- master list). Mirrors sp_DocumentMaintenance_ImportLegacyInsert's shape/logging,
-- but targets the history table with STATUS='4' (OBSOLETE) per the convention in
-- sp_DocumentMaintenance_SupersedeRevision.
-- ============================================================
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaintenance_ImportLegacyHistoryInsert]
	@DOCUMENT_CODE				VARCHAR(25),
	@DOCUMENT_TRANSACTION_NAME	VARCHAR(255),
	@DOCUMENT_ID				INT,
	@LEVEL_CODE					INT,
	@DIVISION					VARCHAR(255),
	@DEPARTMENT					INT,
	@CLASSIFIED					INT,
	@REVISION					INT,
	@DOCUMENT_DATE				DATETIME,
	@FILE_PATH					VARCHAR(255),
	@DOCUMENT_CREATOR			VARCHAR(255),
	@REASON						VARCHAR(255),
	@CREATED_BY					VARCHAR(50),
	@RETURN_MSG					VARCHAR(MAX) OUTPUT
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT
	, @LOCATION VARCHAR(255) = 'sp_DocumentMaintenance_ImportLegacyHistoryInsert'

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Document Maintenance', 'Import Legacy History Insert', @LOCATION, @CREATED_BY

	-- Snapshot nama Division/Department (request Hendra 2026-08-22), lihat
	-- SQL/OrgMasterData_NameSnapshot_Migration.sql.
	DECLARE @snap_DIVISION_NAME VARCHAR(255), @snap_DEPARTMENT_CODE VARCHAR(5), @snap_DEPARTMENT_NAME VARCHAR(255);

	SELECT @snap_DIVISION_NAME = DIVISION_NAME FROM TB_M_DIVISION WHERE DIVISION_CODE = @DIVISION;
	SELECT @snap_DEPARTMENT_CODE = DEPARTMENT_CODE, @snap_DEPARTMENT_NAME = DEPARTMENT_NAME FROM TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @DEPARTMENT;

	-- Section from the code (2026-11-12), same rule as sp_DocumentMaintenance_ImportLegacyInsert:
	-- "ITD/SOP-APP-00/001" -> "00". The DOC_NO counter is raised there, not here,
	-- because every history row's code also has an active row.
	DECLARE @lastSlash INT = CHARINDEX('/', REVERSE(@DOCUMENT_CODE)),
			@seqPrefix VARCHAR(25), @SECTION_CODE VARCHAR(50), @snap_SECTION_NAME VARCHAR(255);

	IF @lastSlash > 1
		SET @seqPrefix = LEFT(@DOCUMENT_CODE, LEN(@DOCUMENT_CODE) - @lastSlash);

	IF @LEVEL_CODE IN (3, 4) AND @seqPrefix IS NOT NULL AND CHARINDEX('-', @seqPrefix) > 0
	BEGIN
		SET @SECTION_CODE = RIGHT(@seqPrefix, CHARINDEX('-', REVERSE(@seqPrefix)) - 1);
		SELECT @snap_SECTION_NAME = SECTION_NAME FROM TB_M_SECTION
		WHERE SECTION_CODE = @SECTION_CODE AND DEPARTMENT_CODE = @snap_DEPARTMENT_CODE;
	END

	-- Level 1/2: company and process from the code, same rule as ImportLegacyInsert.
	DECLARE @COMPANY_CODE VARCHAR(50), @PROCESS_CODE VARCHAR(50);
	IF @LEVEL_CODE IN (1, 2) AND CHARINDEX('/', @DOCUMENT_CODE) > 1
	BEGIN
		SELECT @COMPANY_CODE = SYSTEM_CODE FROM TB_M_SYSTEM
		WHERE SYSTEM_TYPE = 'COMPANY_CODE' AND SYSTEM_CODE = LEFT(@DOCUMENT_CODE, CHARINDEX('/', @DOCUMENT_CODE) - 1);
		IF @LEVEL_CODE = 2 AND CHARINDEX('/', @seqPrefix) > 0
			SELECT @PROCESS_CODE = SYSTEM_CODE FROM TB_M_SYSTEM
			WHERE SYSTEM_TYPE = 'PROCESS_CODE' AND SYSTEM_CODE = RIGHT(@seqPrefix, CHARINDEX('/', REVERSE(@seqPrefix)) - 1);
	END

	INSERT INTO [dbo].[TB_R_DOCUMENT_HISTORY]
		(DOCUMENT_TRANSACTION_ID, DOCUMENT_CODE, DOCUMENT_TRANSACTION_NAME, DOCUMENT_ID, LEVEL_CODE, DIVISION, DIVISION_NAME, DEPARTMENT, DEPARTMENT_CODE, DEPARTMENT_NAME,
		 SECTION_CODE, SECTION_NAME, COMPANY_CODE, PROCESS_CODE, DOCUMENT_TYPE, EXTERNAL_FLAG,
		 CLASSIFIED, REVISION, DOCUMENT_DATE, FILE_PATH, DOCUMENT_CREATOR, REASON, SOURCE,
		 STATUS, APPROVAL_ID,
		 CREATED_BY, CREATED_DT, CHANGED_BY, CHANGED_DT)
	VALUES
		(NULL, @DOCUMENT_CODE, @DOCUMENT_TRANSACTION_NAME, @DOCUMENT_ID, @LEVEL_CODE, @DIVISION, @snap_DIVISION_NAME, @DEPARTMENT, @snap_DEPARTMENT_CODE, @snap_DEPARTMENT_NAME,
		 @SECTION_CODE, @snap_SECTION_NAME, @COMPANY_CODE, @PROCESS_CODE, IIF(@REVISION > 0, '02', '01'), '0',
		 @CLASSIFIED, @REVISION, @DOCUMENT_DATE, @FILE_PATH, @DOCUMENT_CREATOR, @REASON, 'MIGRATION',
		 '4', NULL,
		 @CREATED_BY, GETDATE(), @CREATED_BY, GETDATE())

	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @CREATED_BY
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaintenance_ImportLegacyInsert]
	@DOCUMENT_CODE				VARCHAR(25),
	@DOCUMENT_TRANSACTION_NAME	VARCHAR(255),
	@DOCUMENT_ID				INT,
	@LEVEL_CODE					INT,
	@DIVISION					VARCHAR(255),
	@DEPARTMENT					INT,
	@CLASSIFIED					INT,
	@REVISION					INT,
	@DOCUMENT_DATE				DATETIME,
	@FILE_PATH					VARCHAR(255),
	@DOCUMENT_CREATOR			VARCHAR(255),
	@REASON						VARCHAR(255),
	@CREATED_BY					VARCHAR(50),
	@RETURN_MSG					VARCHAR(MAX) OUTPUT,
	@RETURN_ID					VARCHAR(MAX) OUTPUT,
	-- Recipients already holding this revision, from the master list (2026-11-12):
	-- "DEPARTMENT_ID|yyyy-MM-dd;..." . Empty = no P4D registration, as before.
	@DISTRIBUTION				VARCHAR(MAX) = NULL
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT
	, @LOCATION VARCHAR(255) = 'sp_DocumentMaintenance_ImportLegacyInsert'
	, @REVIEW_CYCLE_MONTHS INT
	, @NEXT_REVIEW_DATE DATETIME
	, @outerTran INT = NULL

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Document Maintenance', 'Import Legacy Insert', @LOCATION, @CREATED_BY

	IF EXISTS (
		SELECT 1 FROM TB_R_DOCUMENT
		WHERE DOCUMENT_CODE = @DOCUMENT_CODE AND ISNULL(DELETE_FLAG, 0) = 0
	)
	BEGIN
		SET @RETURN_ID = 0;
		SET @RETURN_MSG = 'ERROR: Document Code ' + @DOCUMENT_CODE + ' is already registered';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	SELECT @REVIEW_CYCLE_MONTHS = REVIEW_CYCLE_MONTHS FROM TB_M_DOCUMENT WHERE DOCUMENT_ID = @DOCUMENT_ID

	IF @REVIEW_CYCLE_MONTHS IS NOT NULL
	BEGIN
		SET @NEXT_REVIEW_DATE = DATEADD(MONTH, @REVIEW_CYCLE_MONTHS, GETDATE())
	END

	-- Snapshot nama Division/Department (request Hendra 2026-08-22), lihat
	-- SQL/OrgMasterData_NameSnapshot_Migration.sql.
	DECLARE @snap_DIVISION_NAME VARCHAR(255), @snap_DEPARTMENT_CODE VARCHAR(5), @snap_DEPARTMENT_NAME VARCHAR(255);

	SELECT @snap_DIVISION_NAME = DIVISION_NAME FROM TB_M_DIVISION WHERE DIVISION_CODE = @DIVISION;
	SELECT @snap_DEPARTMENT_CODE = DEPARTMENT_CODE, @snap_DEPARTMENT_NAME = DEPARTMENT_NAME FROM TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @DEPARTMENT;

	-- Prefix and sequence number from the code (2026-11-12): "ITD/SOP-APP-00/001"
	-- -> prefix "ITD/SOP-APP-00", number 1. Section (level 3/4) is the part of the
	-- prefix after the last '-', e.g. "00". The template has no Section column, so
	-- without this the migrated documents had no Section.
	DECLARE @lastSlash INT = CHARINDEX('/', REVERSE(@DOCUMENT_CODE)),
			@seqPrefix VARCHAR(25), @seqPart VARCHAR(25), @seqNo INT,
			@SECTION_CODE VARCHAR(50), @snap_SECTION_NAME VARCHAR(255);

	IF @lastSlash > 1
	BEGIN
		SET @seqPrefix = LEFT(@DOCUMENT_CODE, LEN(@DOCUMENT_CODE) - @lastSlash);
		SET @seqPart   = RIGHT(@DOCUMENT_CODE, @lastSlash - 1);
		IF @seqPart NOT LIKE '%[^0-9]%' AND LEN(@seqPart) BETWEEN 1 AND 3
			SET @seqNo = CAST(@seqPart AS INT);
	END

	IF @LEVEL_CODE IN (3, 4) AND @seqPrefix IS NOT NULL AND CHARINDEX('-', @seqPrefix) > 0
	BEGIN
		SET @SECTION_CODE = RIGHT(@seqPrefix, CHARINDEX('-', REVERSE(@seqPrefix)) - 1);
		SELECT @snap_SECTION_NAME = SECTION_NAME FROM TB_M_SECTION
		WHERE SECTION_CODE = @SECTION_CODE AND DEPARTMENT_CODE = @snap_DEPARTMENT_CODE;
	END

	-- Level 1/2 "HMMI/PRO/PD/001": company and (level 2) process from the code, kept only
	-- when they are in the master, like the normal flow stores them.
	DECLARE @COMPANY_CODE VARCHAR(50), @PROCESS_CODE VARCHAR(50);
	IF @LEVEL_CODE IN (1, 2) AND CHARINDEX('/', @DOCUMENT_CODE) > 1
	BEGIN
		SELECT @COMPANY_CODE = SYSTEM_CODE FROM TB_M_SYSTEM
		WHERE SYSTEM_TYPE = 'COMPANY_CODE' AND SYSTEM_CODE = LEFT(@DOCUMENT_CODE, CHARINDEX('/', @DOCUMENT_CODE) - 1);
		IF @LEVEL_CODE = 2 AND CHARINDEX('/', @seqPrefix) > 0
			SELECT @PROCESS_CODE = SYSTEM_CODE FROM TB_M_SYSTEM
			WHERE SYSTEM_TYPE = 'PROCESS_CODE' AND SYSTEM_CODE = RIGHT(@seqPrefix, CHARINDEX('/', REVERSE(@seqPrefix)) - 1);
	END

	-- Own transaction, or a savepoint when the caller already has one.
	SET @outerTran = @@TRANCOUNT;
	IF @outerTran = 0 BEGIN TRANSACTION; ELSE SAVE TRANSACTION ImportLegacyInsert;

	INSERT INTO [dbo].[TB_R_DOCUMENT]
		(DOCUMENT_CODE, DOCUMENT_TRANSACTION_NAME, DOCUMENT_ID, LEVEL_CODE, DIVISION, DIVISION_NAME, DEPARTMENT, DEPARTMENT_CODE, DEPARTMENT_NAME,
		 SECTION_CODE, SECTION_NAME, COMPANY_CODE, PROCESS_CODE, DOCUMENT_TYPE, EXTERNAL_FLAG,
		 CLASSIFIED, REVISION, DOCUMENT_DATE, FILE_PATH, DOCUMENT_CREATOR, REASON, SOURCE,
		 STATUS, APPROVAL_ID, DELETE_FLAG, NEXT_REVIEW_DATE,
		 CREATED_BY, CREATED_DT, CHANGED_BY, CHANGED_DT)
	VALUES
		(@DOCUMENT_CODE, @DOCUMENT_TRANSACTION_NAME, @DOCUMENT_ID, @LEVEL_CODE, @DIVISION, @snap_DIVISION_NAME, @DEPARTMENT, @snap_DEPARTMENT_CODE, @snap_DEPARTMENT_NAME,
		 @SECTION_CODE, @snap_SECTION_NAME, @COMPANY_CODE, @PROCESS_CODE,
		 -- DOCUMENT_TYPE New/Revision and EXTERNAL_FLAG like the normal flow (2026-11-12): the
		 -- User Dashboard and P4D Maintenance searches inner-join DOCUMENT_TYPE.
		 IIF(@REVISION > 0, '02', '01'), '0',
		 @CLASSIFIED, @REVISION, @DOCUMENT_DATE, @FILE_PATH, @DOCUMENT_CREATOR, @REASON, 'MIGRATION',
		 '1', NULL, 0, @NEXT_REVIEW_DATE,
		 @CREATED_BY, GETDATE(), @CREATED_BY, GETDATE())

	SET @RETURN_ID = SCOPE_IDENTITY();

	-- Raise the DOC_NO counter for this prefix (2026-11-12), same rule as the manual
	-- number path in sp_generate_doc_no: only ever upward. Otherwise the next
	-- generated number (e.g. .../001) clashes with a migrated document.
	IF @seqNo IS NOT NULL
	BEGIN
		IF NOT EXISTS (SELECT 1 FROM TB_M_SEQUENCE WHERE SEQ_TYPE = 'DOC_NO' AND SEQ_CODE = @seqPrefix)
			INSERT INTO TB_M_SEQUENCE (SEQ_TYPE, SEQ_CODE, SEQ_NO, CREATED_BY, CREATED_DT, CHANGED_BY, CHANGED_DT)
			VALUES ('DOC_NO', @seqPrefix, @seqNo, @CREATED_BY, GETDATE(), @CREATED_BY, GETDATE());
		ELSE
			UPDATE TB_M_SEQUENCE
			SET SEQ_NO = @seqNo, CHANGED_BY = @CREATED_BY, CHANGED_DT = GETDATE()
			WHERE SEQ_TYPE = 'DOC_NO' AND SEQ_CODE = @seqPrefix AND SEQ_NO < @seqNo;
	END

	-- Distribution already done on paper (2026-11-12, agreed with QMS): register the
	-- document in P4D in its final state - registration Sent (5), every recipient
	-- sent (1) on the date of the master list, and acknowledged on that same date
	-- (TB_R_PUBLISH_HISTORY), so the document is Published (5). Same rows the normal
	-- flow leaves behind (sp_P4DMaintenance_Insert / SendDistributionAll /
	-- sp_UserDashboard_Acknowledge). The P4D registration also lets the document be
	-- revised later (sp_DocumentMaintenance_Insert requires it).
	IF NULLIF(LTRIM(RTRIM(@DISTRIBUTION)), '') IS NOT NULL
	BEGIN
		DECLARE @dist TABLE (DEPARTMENT_ID INT PRIMARY KEY, DIST_DATE DATE);
		DECLARE @CTRL_ID INT;

		INSERT INTO @dist (DEPARTMENT_ID, DIST_DATE)
		SELECT CAST(LEFT(v, CHARINDEX('|', v) - 1) AS INT), MIN(CAST(SUBSTRING(v, CHARINDEX('|', v) + 1, 10) AS DATE))
		FROM (SELECT LTRIM(RTRIM(value)) AS v FROM STRING_SPLIT(@DISTRIBUTION, ';')) s
		WHERE CHARINDEX('|', v) > 1
		GROUP BY CAST(LEFT(v, CHARINDEX('|', v) - 1) AS INT);

		IF EXISTS (SELECT 1 FROM @dist d WHERE NOT EXISTS (SELECT 1 FROM TB_M_DEPARTMENT m WHERE m.DEPARTMENT_ID = d.DEPARTMENT_ID))
			THROW 50001, 'A distribution department is not in Department master.', 1;

		INSERT INTO TB_R_CTRL_DOCUMENT
			(DOCUMENT_CODE, DOCUMENT_NAME, DOCUMENT_TYPE, PROCESS_CODE, COMPANY_CODE, SECTION_CODE, ITEM_CHANGED, REASON,
			 EXTERNAL_FLAG, REFERENCE_NO, SOURCE, DOCUMENT_DATE, FILE_PATH, STATUS, REVISION, APPROVAL_ID, DELETE_FLAG,
			 DEPARTMENT_ID, DEPARTMENT_CODE, DEPARTMENT_NAME, DIVISION, DIVISION_NAME, OPERATION_TYPE, DOCUMENT_TRANSACTION_ID,
			 REMARKS, CREATED_BY, CREATED_DT, CHANGED_BY, CHANGED_DT)
		SELECT DOCUMENT_CODE, DOCUMENT_TRANSACTION_NAME, DOCUMENT_TYPE, PROCESS_CODE, COMPANY_CODE, SECTION_CODE, ITEM_CHANGED, REASON,
			 EXTERNAL_FLAG, REFERENCE_NO, SOURCE, DOCUMENT_DATE, FILE_PATH, '5', REVISION, APPROVAL_ID, 0,
			 DEPARTMENT, DEPARTMENT_CODE, DEPARTMENT_NAME, DIVISION, DIVISION_NAME, 1, DOCUMENT_TRANSACTION_ID,
			 'Distribution imported from the master list', @CREATED_BY, GETDATE(), @CREATED_BY, GETDATE()
		FROM TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @RETURN_ID;
		SET @CTRL_ID = SCOPE_IDENTITY();

		INSERT INTO TB_R_DOCUMENT_DISTRIBUTION
			(DOCUMENT_TRANSACTION_ID, DEPARTMENT_ID, DISTRIBUTION_DATE, STATUS, DIVISION, DIVISION_NAME, DEPARTMENT_CODE, DEPARTMENT_NAME,
			 CREATED_BY, CREATED_DT, CHANGED_BY, CHANGED_DT)
		SELECT @RETURN_ID, d.DEPARTMENT_ID, d.DIST_DATE, '1', m.DIVISION, v.DIVISION_NAME, m.DEPARTMENT_CODE, m.DEPARTMENT_NAME,
			 @CREATED_BY, GETDATE(), @CREATED_BY, GETDATE()
		FROM @dist d
		JOIN TB_M_DEPARTMENT m ON m.DEPARTMENT_ID = d.DEPARTMENT_ID
		LEFT JOIN TB_M_DIVISION v ON v.DIVISION_CODE = m.DIVISION;

		-- Acknowledged when the paper copy was handed over.
		INSERT INTO TB_R_PUBLISH_HISTORY
			(DOCUMENT_CTRL_ID, DEPARTMENT_ID, DEPARTMENT_CODE, DEPARTMENT_NAME, CREATED_BY, CREATED_DT, CHANGED_BY, CHANGED_DT)
		SELECT @CTRL_ID, d.DEPARTMENT_ID, m.DEPARTMENT_CODE, m.DEPARTMENT_NAME,
			 @CREATED_BY, CAST(d.DIST_DATE AS DATETIME), @CREATED_BY, GETDATE()
		FROM @dist d
		JOIN TB_M_DEPARTMENT m ON m.DEPARTMENT_ID = d.DEPARTMENT_ID;

		UPDATE TB_R_DOCUMENT SET STATUS = '5' WHERE DOCUMENT_TRANSACTION_ID = @RETURN_ID;
	END

	IF @outerTran = 0 COMMIT TRANSACTION;

	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @CREATED_BY
	RETURN 1;
END TRY
BEGIN CATCH
	IF @outerTran = 0 AND @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
	ELSE IF @outerTran > 0 AND XACT_STATE() = 1 ROLLBACK TRANSACTION ImportLegacyInsert;
	SET @RETURN_ID = 0;
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaintenance_Insert]
		@DOCUMENT_TRANSACTION_ID int,
		@DOCUMENT_ID varchar(255),
		@DOCUMENT_CODE varchar(50),
		@DOCUMENT_TRANSACTION_NAME varchar(255),
		@DOCUMENT_TYPE varchar(50),
		@PROCESS_CODE varchar(50),
		@COMPANY_CODE varchar(50),
		--@DEPARTMENT_CODE varchar(50),
		@SECTION_CODE varchar(50),
		@ITEM_CHANGED varchar(255),
		@REASON varchar(255),
		@EXTERNAL_FLAG varchar(1),
		@REFERENCE_NO varchar(255),
		@SOURCE varchar(255),
		@DOCUMENT_DATE datetime,
		@FILE_PATH varchar(255),
		@STATUS varchar(1),
		@REVISION int,
		@APPROVAL_ID int,
		@DELETE_FLAG int,
		@DIVISION varchar(255),
		@CLASSIFIED varchar(255),
		@DEPARTMENT_ID int,
		@IMPACT_OTHER_FLAG CHAR(1),
		@LEVEL_CODE int,
		@CREATED_BY varchar(50),
		@CHANGED_BY varchar(50),
		@MENU_ID varchar(50),
		@DOCUMENT_CREATOR VARCHAR(50),
		@MANUAL_SEQ_NO INT = NULL,
		-- Fitur "Divisi Terkait" (SPR/SIPOCOR Level 2, request Hendra 2026-08-20) -
		-- daftar "KODE:ROLE" dipisah koma (mis. 'CED:MAIN_PIC,FAD:RELATED,
		-- ITD:NOTE_RELATED'), NULL/kosong kalau dokumen ini tidak pakai fitur
		-- Divisi Terkait. ROLE kosong/tanpa ':' dianggap 'RELATED' (default lama,
		-- backward compatible).
		@RELATED_DIVISIONS VARCHAR(MAX) = NULL,
		@RETURN_MSG VARCHAR(MAX) OUTPUT,
		@RETURN_ID	 		VARCHAR(MAX) OUTPUT,
		-- Ganti nomor saat revisi (Organization Change tahap 3, 2026-11-19): 1 = the revision gets a new
		-- number from the current owner department; the old number is kept in PREVIOUS_DOCUMENT_CODE.
		-- Last parameter, passed by name, so the positional call of the older parameters is unchanged.
		@RENUMBER BIT = 0
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT
	, @LOCATION VARCHAR(255) = 'sp_DocumentMaintenance_Insert'
	, @rev_DOCUMENT_TRANSACTION_ID int
	, @rev_DOCUMENT_ID int
	, @rev_REVISION int
	, @rev_STEP int = 1
	, @rev_STATUS varchar(1)
	, @rev_PREVIOUS_CODE varchar(50)
	, @OLD_DOCUMENT_CODE varchar(50)
	, @NUMBER_TEMPLATE varchar(200)

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Document Maintenance', 'Insert', @LOCATION, @CREATED_BY

	IF ISNULL(@DOCUMENT_TYPE, '') = '' OR ISNULL(@DOCUMENT_TYPE, 'null') = 'null'
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Type should not be null';
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	-- the number format of this level (P9, 2026-11-26): which parts the number needs ({PROCESS}) comes from it
	SET @NUMBER_TEMPLATE = dbo.fn_NumberFormat_Template(@LEVEL_CODE);

		IF @DOCUMENT_TYPE = '02'
		BEGIN
			IF @DOCUMENT_CODE IS NULL OR LEN(@DOCUMENT_CODE) < 1
			BEGIN
				SET @RETURN_MSG = 'ERROR: Document No should not be null';
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
		END

		IF @LEVEL_CODE IS NULL OR LEN(@LEVEL_CODE) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Document Level should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		-- Document Code (kategori TB_M_DOCUMENT) wajib: tanpa ini Type 01 lolos sampai
		-- sp_generate_doc_no -> sp_GetNextSeqNo dan gagal insert SEQ_CODE NULL (2026-11-04)
		IF @DOCUMENT_ID IS NULL OR LEN(@DOCUMENT_ID) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Document Code should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		IF @DOCUMENT_TRANSACTION_NAME IS NULL OR LEN(@DOCUMENT_TRANSACTION_NAME) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Document Name should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		IF @CLASSIFIED IS NULL OR LEN(@CLASSIFIED) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Classified Code should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		IF @COMPANY_CODE IS NULL OR LEN(@COMPANY_CODE) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Company Code should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		-- the process code is part of the number only where the format of this level uses it (Level 2)
		IF CHARINDEX('{PROCESS}', ISNULL(@NUMBER_TEMPLATE, '')) > 0
		BEGIN
			IF @PROCESS_CODE IS NULL OR LEN(@PROCESS_CODE) < 1
			BEGIN
				SET @RETURN_MSG = 'ERROR: Process Code should not be null';
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
		END

		IF @DIVISION IS NULL OR LEN(@DIVISION) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Division Code should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		IF @DEPARTMENT_ID IS NULL OR LEN(@DEPARTMENT_ID) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Department Code should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		IF RIGHT(@DOCUMENT_CODE, 1) IN ('3', '4')
		BEGIN
			IF @SECTION_CODE IS NULL OR LEN(@SECTION_CODE) < 1
			BEGIN
				SET @RETURN_MSG = 'ERROR: Section should not be null';
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
		END

	IF @DOCUMENT_DATE IS NULL OR LEN(@DOCUMENT_DATE) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Date should not be null';
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	IF @DOCUMENT_CREATOR IS NULL OR LEN(@DOCUMENT_CREATOR) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Creator should not be null';
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	IF @FILE_PATH IS NULL OR LEN(@FILE_PATH) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Upload should not be null';
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	IF @DOCUMENT_TYPE = '02' --REVISION
	BEGIN
		-- Concurrency (2026-11-21): one revision of a document at a time. The "a revision is
		-- already pending" checks below read, then the INSERT much later writes; two users revising
		-- the same document at the same moment both passed them. Without a new number the unique
		-- index stopped the second with a raw SQL error; WITH a new number (@RENUMBER) both got
		-- different numbers and two pending revisions replaced the same document. The lock is held
		-- until DocumentMaintenanceController commits, so the second request waits, then sees the
		-- first one's pending revision and gets the normal message.
		IF @@TRANCOUNT = 0
		BEGIN
			SET @RETURN_MSG = 'ERROR: A revision must be saved inside a transaction.';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		DECLARE @revLock INT, @revLockResource NVARCHAR(255) = N'DOCUMENT_REVISION:' + @DOCUMENT_CODE;
		EXEC @revLock = sp_getapplock
			@Resource = @revLockResource,
			@LockMode = 'Exclusive',
			@LockOwner = 'Transaction',
			@LockTimeout = 30000;

		IF @revLock < 0
		BEGIN
			SET @RETURN_MSG = 'ERROR: Document ' + @DOCUMENT_CODE + ' is being revised by another user right now. Please try again.';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		-- The revision being revised is the one in force (Approved / Published), newest first; a
		-- correction of a revision rejected in P4D has the same revision number (2026-12-10). Before,
		-- this read every row without TOP 1, so the variables took the LAST row of the ordering - the
		-- lowest revision - and a revision rejected in approval was never the base either.
		SELECT TOP 1 @rev_DOCUMENT_TRANSACTION_ID = DOCUMENT_TRANSACTION_ID
			,@rev_DOCUMENT_ID = DOCUMENT_ID, @rev_REVISION = REVISION, @rev_STATUS = STATUS, @rev_PREVIOUS_CODE = PREVIOUS_DOCUMENT_CODE
		FROM TB_R_DOCUMENT
		WHERE DOCUMENT_CODE = @DOCUMENT_CODE AND ISNULL(DELETE_FLAG, 0) = 0
		ORDER BY CASE WHEN STATUS IN ('1', '5') THEN 0 ELSE 1 END, REVISION DESC, DOCUMENT_TRANSACTION_ID DESC

		-- Obsolete-control fix (Jul 2026): dokumen lama TIDAK lagi diarsipkan/dihapus di
		-- sini. Ia tetap current sampai revisi baru ini benar-benar disetujui
		-- (lihat sp_DocumentMaintenance_SupersedeRevision, dipanggil dari langkah
		-- approval terakhir). Guard di bawah mencegah dua draft revisi berjalan
		-- bersamaan untuk dokumen yang sama. (2026-12-10: checked on its own - the variable above
		-- never held the pending row, so this guard never fired and only the unique index stopped a
		-- second revision, with a raw SQL error.)
		IF EXISTS (SELECT 1 FROM TB_R_DOCUMENT WHERE DOCUMENT_CODE = @DOCUMENT_CODE
		           AND ISNULL(DELETE_FLAG, 0) = 0 AND STATUS = '0')
		BEGIN
			SET @RETURN_MSG = 'ERROR: A revision is already pending approval for this document';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		-- a pending revision that got a new number carries this number as its reference (2026-11-19)
		IF EXISTS (SELECT 1 FROM TB_R_DOCUMENT WHERE PREVIOUS_DOCUMENT_CODE = @DOCUMENT_CODE AND DOCUMENT_CODE <> @DOCUMENT_CODE
		           AND STATUS = '0' AND ISNULL(DELETE_FLAG, 0) = 0)
		BEGIN
			SET @RETURN_MSG = 'ERROR: A revision with a new number is already pending approval for this document';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		-- P4D-gated revision (Jul 2026, guard tetap - side effect pindah Aug 2026):
		-- a revision may only be started once the CURRENT revision of this document
		-- has been registered in P4D Maintenance (an active, non-deleted
		-- TB_R_CTRL_DOCUMENT row with OPERATION_TYPE = 1 - same definition of
		-- "registered" used by GetDocumentCodeLoginBased's NOT_EXIST_FLAG filter).
		-- CUMA DICEK di sini, TIDAK DIHAPUS - dokumen lama (rev sebelumnya) masih
		-- STATUS Approved/Published dan masih beredar resmi selama revisi ini masih
		-- Draft/pending approval, jadi registrasi P4D-nya harus tetap terlihat di
		-- grid P4D Maintenance selama itu (dulu baris ini langsung soft-delete di
		-- sini, bikin dokumen yang masih sah hilang dari P4D selama revisi pending -
		-- request Hendra 2026-08-16, ditemukan lewat pengujian). Retire registrasi
		-- P4D yang lama sekarang dipindah ke sp_DocumentMaintenance_SupersedeRevision,
		-- bareng saat dokumen lama benar-benar digantikan (revisi ini disetujui
		-- penuh) - bukan saat revisi BARU DIBUAT. Double-revision (2 draft revisi
		-- berjalan bersamaan) sudah dicegah terpisah oleh guard @rev_STATUS = '0'
		-- di atas, jadi tidak perlu soft-delete P4D untuk itu.
		IF NOT EXISTS (
			SELECT 1 FROM TB_R_CTRL_DOCUMENT ctrl
			WHERE ctrl.DOCUMENT_CODE = @DOCUMENT_CODE
			AND ISNULL(ctrl.DELETE_FLAG, 0) = 0
			AND ctrl.OPERATION_TYPE = 1
		)
		BEGIN
			SET @RETURN_MSG = 'ERROR: This document has not been registered in P4D Maintenance yet - register it in P4DMaintenance before creating a revision';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END
	END

	-- Revision number (2026-12-10, Hendra): it only goes up once QMS has accepted the current
	-- revision in P4D. When the registration of the current revision was rejected (and it was
	-- never accepted or sent), the corrected document keeps the same revision number; the rejected
	-- row moves to the history when the correction is approved (sp_DocumentMaintenance_SupersedeRevision).
	IF @DOCUMENT_TYPE = '02'
		AND EXISTS (SELECT 1 FROM TB_R_CTRL_DOCUMENT C WHERE C.DOCUMENT_TRANSACTION_ID = @rev_DOCUMENT_TRANSACTION_ID
		            AND ISNULL(C.DELETE_FLAG, 0) = 0 AND C.OPERATION_TYPE = 1 AND C.STATUS = '3')
		AND NOT EXISTS (SELECT 1 FROM TB_R_CTRL_DOCUMENT C WHERE C.DOCUMENT_TRANSACTION_ID = @rev_DOCUMENT_TRANSACTION_ID
		            AND ISNULL(C.DELETE_FLAG, 0) = 0 AND C.OPERATION_TYPE = 1 AND C.STATUS IN ('2', '5', '6'))
		SET @rev_STEP = 0;

	-- Ganti nomor saat revisi (2026-11-19, QMS): the revision gets a new number built from the
	-- current owner (department, section, category, process, company) like a new document; the
	-- old number becomes its reference. The revision number continues. Without @RENUMBER a
	-- revision keeps the number and carries the reference of an earlier change forward.
	IF @DOCUMENT_TYPE = '02'
	BEGIN
		SET @OLD_DOCUMENT_CODE = @rev_PREVIOUS_CODE;
		IF @RENUMBER = 1
		BEGIN
			DECLARE @rn_DEPARTMENT_CODE VARCHAR(50), @rn_DOC_CODE VARCHAR(50), @rn_NEW_CODE VARCHAR(25), @rn_MSG VARCHAR(500);
			SET @rn_DEPARTMENT_CODE = (SELECT DEPARTMENT_CODE FROM TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @DEPARTMENT_ID);
			SET @rn_DOC_CODE = (SELECT DOCUMENT_CODE FROM TB_M_DOCUMENT WHERE DOCUMENT_ID = ISNULL(@rev_DOCUMENT_ID, @DOCUMENT_ID));

			EXEC sp_generate_doc_no
				@LEVEL_CODE, @DIVISION, @rn_DEPARTMENT_CODE, @SECTION_CODE, @rn_DOC_CODE,
				@PROCESS_CODE, @COMPANY_CODE, @DOCUMENT_DATE, NULL,
				@rn_NEW_CODE OUTPUT, @rn_MSG OUTPUT;

			IF @rn_MSG IS NOT NULL OR @rn_NEW_CODE IS NULL
			BEGIN
				SET @RETURN_MSG = ISNULL(@rn_MSG, 'ERROR: The new document number could not be made');
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
			IF @rn_NEW_CODE = @DOCUMENT_CODE
			BEGIN
				SET @RETURN_MSG = 'ERROR: The new number would be the same as the current one; save the revision without changing the number';
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
			IF EXISTS (SELECT 1 FROM TB_R_DOCUMENT WHERE DOCUMENT_CODE = @rn_NEW_CODE AND ISNULL(DELETE_FLAG, 0) = 0)
			   OR EXISTS (SELECT 1 FROM TB_R_DOCUMENT_HISTORY WHERE DOCUMENT_CODE = @rn_NEW_CODE)
			BEGIN
				SET @RETURN_MSG = 'ERROR: The new number ' + @rn_NEW_CODE + ' is already used by another document. Check Document Numbering for this department';
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END

			SET @OLD_DOCUMENT_CODE = @DOCUMENT_CODE;
			SET @DOCUMENT_CODE = @rn_NEW_CODE;
		END
	END

	IF @DOCUMENT_TYPE = '01' --IF NEW, GENERATE DOC NO
	BEGIN
			-- Updated By Arie (2023-08-24)
			DECLARE @DEPARTMENT_CODE VARCHAR(50), @DOC_CODE VARCHAR(50);
			SET @DEPARTMENT_CODE = (SELECT DEPARTMENT_CODE FROM TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @DEPARTMENT_ID);
			SET @DOC_CODE = (SELECT DOCUMENT_CODE FROM TB_M_DOCUMENT WHERE DOCUMENT_ID = @DOCUMENT_ID);
			SET @rev_DOCUMENT_ID = @DOCUMENT_ID

			DECLARE @genDocNoMsg VARCHAR(500);
			EXEC sp_generate_doc_no
				@LEVEL_CODE,
				@DIVISION,
				@DEPARTMENT_CODE,
				@SECTION_CODE,
				@DOC_CODE,
				@PROCESS_CODE,
				@COMPANY_CODE,
				@DOCUMENT_DATE,
				@MANUAL_SEQ_NO,
				@DOCUMENT_CODE OUTPUT,
				@genDocNoMsg OUTPUT

			IF @genDocNoMsg IS NOT NULL
			BEGIN
				SET @RETURN_MSG = @genDocNoMsg;
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
	END

	-- Create Workflow Document
	DECLARE @RETVAL INT;
	-- @DOCUMENT_ID: alur khusus Document Category bila ada (2026-11-06).
	-- @rev_DOCUMENT_ID = kategori dokumen, terisi baik untuk dokumen baru maupun revisi.
	EXEC @RETVAL = sp_WorkflowDoc_Create @LEVEL_CODE, @CREATED_BY, NULL, @MENU_ID, @DOCUMENT_CREATOR, @RETURN_MSG OUTPUT, @APPROVAL_ID OUTPUT, @DOCUMENT_ID = @rev_DOCUMENT_ID,
		@DIVISION = @DIVISION, @DEPARTMENT_ID = @DEPARTMENT_ID, @SECTION_CODE = @SECTION_CODE  -- approvers of the owning department (2026-11-17)
	IF @RETVAL = 1
	BEGIN
		EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @CREATED_BY
	END
	ELSE BEGIN
	SET @RETURN_ID = 0;
	RETURN 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	-- Divisi Terkait (SPR/SIPOCOR Level 2) - validasi tiap divisi terkait
	-- punya Div Head terdaftar (POSITION_ID=4), gagal cepat kalau tidak,
	-- SEBELUM dokumen jadi dibuat. TIDAK LAGI menambah langkah ke approval
	-- chain (TB_R_APPROVAL_D) - acknowledgment "Mengetahui" sekarang
	-- sepenuhnya terpisah, dilacak lewat kolom ACKNOWLEDGED_* di
	-- TB_R_DOCUMENT_RELATED_DIVISION sendiri (lihat
	-- sp_DocumentMaintenance_AcknowledgeRelatedDivision) - bukan bagian dari
	-- approval berjenjang biasa lagi (request Hendra 2026-08-20, koreksi
	-- desain sebelumnya yang menumpangkannya ke TB_R_APPROVAL_D).
	IF @RELATED_DIVISIONS IS NOT NULL AND LEN(@RELATED_DIVISIONS) > 0
	BEGIN
		DECLARE @missingDivision VARCHAR(10);

		-- "KODE:ROLE" -> ambil KODE saja (bagian sebelum ':') buat validasi Div
		-- Head - ROLE-nya tidak relevan di sini, semua role tetap perlu Div Head
		-- terdaftar.
		SELECT TOP 1 @missingDivision = LEFT(v, pos - 1)
		FROM (
			SELECT LTRIM(RTRIM(value)) AS v
			FROM STRING_SPLIT(@RELATED_DIVISIONS, ',')
			WHERE LEN(LTRIM(RTRIM(value))) > 0
		) trimmed
		CROSS APPLY (SELECT CHARINDEX(':', v + ':') AS pos) p
		WHERE NOT EXISTS (
				SELECT 1 FROM [dbo].[TB_M_USER_POS]
				WHERE POSITION_ID = 4 AND DIVISION = LEFT(v, pos - 1)
			);

		IF @missingDivision IS NOT NULL
		BEGIN
			SET @RETURN_MSG = 'ERROR: Div. Head belum terdaftar untuk divisi ' + @missingDivision + ' - tidak bisa menambahkan Divisi Terkait.';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END
	END

	-- Snapshot nama Division/Department/Section (request Hendra 2026-08-22) -
	-- dibekukan SEKALI di sini saat record dibuat, supaya rename nama di
	-- Master Data tidak ikut mengubah tampilan dokumen yang sudah ada (lihat
	-- SQL/OrgMasterData_NameSnapshot_Migration.sql). Kode/ID tetap sumber
	-- kebenaran untuk relasi - kolom ini murni untuk display/print histori.
	DECLARE @snap_DIVISION_NAME VARCHAR(255), @snap_DEPARTMENT_CODE VARCHAR(5),
					@snap_DEPARTMENT_NAME VARCHAR(255), @snap_SECTION_NAME VARCHAR(255);

	SELECT @snap_DIVISION_NAME = DIV.DIVISION_NAME
	FROM [dbo].[TB_M_DIVISION] DIV WHERE DIV.DIVISION_CODE = @DIVISION;

	SELECT @snap_DEPARTMENT_CODE = DEP.DEPARTMENT_CODE, @snap_DEPARTMENT_NAME = DEP.DEPARTMENT_NAME
	FROM [dbo].[TB_M_DEPARTMENT] DEP WHERE DEP.DEPARTMENT_ID = @DEPARTMENT_ID;

	SELECT @snap_SECTION_NAME = SEC.SECTION_NAME
	FROM [dbo].[TB_M_SECTION] SEC WHERE SEC.SECTION_CODE = @SECTION_CODE AND SEC.DEPARTMENT_CODE = @snap_DEPARTMENT_CODE;

	INSERT INTO [dbo].[TB_R_DOCUMENT]
           ([DOCUMENT_CODE]
           ,[DOCUMENT_TRANSACTION_NAME]
           ,[DOCUMENT_TYPE]
           ,[PROCESS_CODE]
           ,[COMPANY_CODE]
           ,[SECTION_CODE]
           ,[SECTION_NAME]
           ,[ITEM_CHANGED]
           ,[REASON]
           ,[EXTERNAL_FLAG]
           ,[REFERENCE_NO]
           ,[SOURCE]
           ,[DOCUMENT_DATE]
           ,[FILE_PATH]
           ,[STATUS]
           ,[REVISION]
           ,[APPROVAL_ID]
           ,[LEVEL_CODE]
           ,[DOCUMENT_ID]
           ,[DELETE_FLAG]
           ,[CREATED_BY]
           ,[CREATED_DT]
           ,[CHANGED_BY]
           ,[CHANGED_DT]
		   ,DIVISION
		   ,DIVISION_NAME
		   ,CLASSIFIED
		   ,DEPARTMENT
		   ,DEPARTMENT_CODE
		   ,DEPARTMENT_NAME
			 ,IMPACT_OTHER_FLAG
			 ,DOCUMENT_CREATOR
			 ,PREVIOUS_DOCUMENT_CODE)
     VALUES
           (@DOCUMENT_CODE
           ,@DOCUMENT_TRANSACTION_NAME
           ,@DOCUMENT_TYPE
           ,@PROCESS_CODE
           ,@COMPANY_CODE
           ,@SECTION_CODE
           ,@snap_SECTION_NAME
           ,@ITEM_CHANGED
           ,@REASON
           ,@EXTERNAL_FLAG
           ,@REFERENCE_NO
           ,@SOURCE
           ,@DOCUMENT_DATE
           ,@FILE_PATH
           ,0--@STATUS
           ,IIF(@DOCUMENT_TYPE = '02', @rev_REVISION + @rev_STEP, 0)
           ,@APPROVAL_ID
           ,@LEVEL_CODE
           ,@rev_DOCUMENT_ID
           ,0
           ,@CREATED_BY
           ,GETDATE()
           ,@CHANGED_BY
           ,GETDATE()
		   ,@DIVISION
		   ,@snap_DIVISION_NAME
		   ,@CLASSIFIED
		   ,@DEPARTMENT_ID
		   ,@snap_DEPARTMENT_CODE
		   ,@snap_DEPARTMENT_NAME
			 ,@IMPACT_OTHER_FLAG
			 ,@DOCUMENT_CREATOR
			 ,IIF(@DOCUMENT_TYPE = '02', @OLD_DOCUMENT_CODE, NULL))

	DECLARE @curr_DOCUMENT_TRANSACTION_ID int
	SET @curr_DOCUMENT_TRANSACTION_ID = SCOPE_IDENTITY();

	IF @RELATED_DIVISIONS IS NOT NULL AND LEN(@RELATED_DIVISIONS) > 0
	BEGIN
		INSERT INTO [dbo].[TB_R_DOCUMENT_RELATED_DIVISION] (DOCUMENT_TRANSACTION_ID, DIVISION_CODE, DIVISION_NAME, DIVISION_ROLE, CREATED_BY, CREATED_DT)
		SELECT @curr_DOCUMENT_TRANSACTION_ID,
			   LEFT(v, pos - 1),
			   DIV.DIVISION_NAME,
			   ISNULL(NULLIF(LTRIM(RTRIM(SUBSTRING(v, pos + 1, 20))), ''), 'RELATED'),
			   @CREATED_BY, GETDATE()
		FROM (
			SELECT LTRIM(RTRIM(value)) AS v
			FROM STRING_SPLIT(@RELATED_DIVISIONS, ',')
			WHERE LEN(LTRIM(RTRIM(value))) > 0
		) trimmed
		CROSS APPLY (SELECT CHARINDEX(':', v + ':') AS pos) p
		LEFT JOIN [dbo].[TB_M_DIVISION] DIV ON DIV.DIVISION_CODE = LEFT(v, pos - 1);
	END

	IF @DOCUMENT_TYPE = '02' --REVISION
	BEGIN
		INSERT INTO [dbo].[TB_R_DOCUMENT_DISTRIBUTION]
           ([DOCUMENT_TRANSACTION_ID]
           ,[DEPARTMENT_ID]
           ,[DISTRIBUTION_DATE]
           ,[STATUS]
           ,[CREATED_BY]
           ,[CREATED_DT]
           ,[CHANGED_BY]
           ,[CHANGED_DT]
           ,[DIVISION]
           ,[DIVISION_NAME]
           ,[DEPARTMENT_CODE]
           ,[DEPARTMENT_NAME])
     SELECT
            @curr_DOCUMENT_TRANSACTION_ID
           ,DEPARTMENT_ID
           ,NULL
           ,0
           ,@CREATED_BY
           ,GETDATE()
           ,@CHANGED_BY
           ,GETDATE()
           ,DIVISION
           ,DIVISION_NAME
           ,DEPARTMENT_CODE
           ,DEPARTMENT_NAME
		FROM TB_R_DOCUMENT_DISTRIBUTION
		WHERE DOCUMENT_TRANSACTION_ID = @rev_DOCUMENT_TRANSACTION_ID

		-- Registrasi P4D dokumen lama SENGAJA TIDAK di-soft-delete di sini lagi -
		-- lihat komentar di guard P4D-gated revision di atas. Pindah ke
		-- sp_DocumentMaintenance_SupersedeRevision (request Hendra 2026-08-16).
	END

	-- Obsolete-control fix (Jul 2026): baris lama TIDAK dihapus di sini lagi.
	-- (dulu: DELETE FROM TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @rev_DOCUMENT_TRANSACTION_ID)
	-- Ia tetap ada & current sampai revisi baru ini disetujui penuh.

	UPDATE TB_R_APPROVAL_H
	SET TRANSACTION_ID = @curr_DOCUMENT_TRANSACTION_ID
	WHERE APPROVAL_ID = @APPROVAL_ID

	SET @RETURN_ID = @curr_DOCUMENT_TRANSACTION_ID
	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @CREATED_BY
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_ID = 0;
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaintenance_Masterlist]
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        D.DOCUMENT_TRANSACTION_ID,
        D.DOCUMENT_CODE,
        D.DOCUMENT_TRANSACTION_NAME,
        DCAT.DOCUMENT_NAME AS DOCUMENT_CATEGORY,
        D.DIVISION,
        ISNULL(D.DIVISION_NAME, DSYS.DIVISION_NAME) AS DIVISION_NAME,
        D.DEPARTMENT,
        ISNULL(D.DEPARTMENT_CODE, DEP.DEPARTMENT_CODE) AS DEPARTMENT_CODE,
        ISNULL(D.DEPARTMENT_NAME, DEP.DEPARTMENT_NAME) AS DEPARTMENT_NAME,
        CLSYS.SYSTEM_VALUE AS CLASSIFIED_VAL,
        D.REVISION,
        D.STATUS,
        SYS.SYSTEM_VALUE AS STATUS_DISPLAY,
        D.DOCUMENT_DATE,
        D.ITEM_CHANGED,
        D.REASON,
        D.DOCUMENT_CREATOR,
        D.FILE_PATH,
        D.CREATED_BY,
        D.CREATED_DT,
        D.CHANGED_BY,
        D.CHANGED_DT
    FROM [dbo].[TB_R_DOCUMENT] D
    LEFT JOIN [dbo].[TB_M_DEPARTMENT] DEP ON DEP.DEPARTMENT_ID = D.DEPARTMENT
    LEFT JOIN [dbo].[TB_M_DIVISION] DSYS ON DSYS.DIVISION_CODE = D.DIVISION
    LEFT JOIN [dbo].[TB_M_SYSTEM] SYS ON SYS.SYSTEM_TYPE = 'DOC_STATUS' AND SYS.SYSTEM_CODE = ISNULL(D.STATUS, '0')
    LEFT JOIN [dbo].[TB_M_SYSTEM] CLSYS ON CLSYS.SYSTEM_TYPE = 'CLASSIFIED' AND CLSYS.SYSTEM_CODE = ISNULL(D.CLASSIFIED, '0')
    LEFT JOIN [dbo].[TB_M_DOCUMENT] DCAT ON DCAT.DOCUMENT_ID = D.DOCUMENT_ID
    WHERE ISNULL(D.DELETE_FLAG, 0) = 0
    ORDER BY D.DOCUMENT_CODE;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- =====================================================================
-- Tambah kolom P4D_STATUS_VAL ke entity DocumentMaintenance (TB_R_DOCUMENT)
-- supaya grid DocumentMaintenance/Index bisa menampilkan status dokumen
-- di P4D (Draft/On Progress/Received/Rejected/Sent/Partially Sent/Deleted)
-- tanpa harus buka menu P4D terpisah.
--
-- PENTING: model C# DocumentMaintenance.cs dipakai bareng (FromSqlRaw)
-- oleh BEBERAPA stored procedure berbeda, bukan cuma
-- sp_DocumentMaintenance_Search. EF Core FromSqlRaw<T> mewajibkan SEMUA
-- kolom yang di-map ke property T ada di hasil query, kalau tidak akan
-- error runtime "required column was not present" (lihat memory:
-- dms-fromsqlraw-column-parity-bug - job reminder dokumen pernah gagal
-- 129x gara-gara pola ini). Makanya di sini SEMUA SP yang dipetakan ke
-- DocumentMaintenance ikut ditambah kolom P4D_STATUS_VAL (isinya blank/
-- NULL kalau memang tidak relevan untuk SP tsb) - bukan cuma satu SP.
--
-- Jalankan di database DMS_NEW
-- =====================================================================

-- 1) sp_DocumentMaintenance_Search - grid utama DocumentMaintenance/Index.
--    Nilai P4D_STATUS_VAL = label status dari baris TB_R_CTRL_DOCUMENT
--    TERBARU (DOCUMENT_CTRL_ID terbesar) yang belum dihapus untuk
--    DOCUMENT_CODE tsb. Kosong ('') kalau belum pernah didaftarkan ke P4D.
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaintenance_Search]
	@DOCUMENT_TRANSACTION_ID 	INT,
	@DOCUMENT_CODE			VARCHAR(255),
	@DIVISION				  	VARCHAR(50),
	@DEPARTMENT_ID	  	INT,
	@DEPARTMENT_CODE  	VARCHAR(5),
	@DOCUMENT_TRANSACTION_NAME  		VARCHAR(255),
	@YEAR								VARCHAR(4),
	@STATUS							CHAR,
	@NOT_EXIST_FLAG 		char,
	@REVISION_ALLOWAL_FLAG	char,
	@EXCLUDE_MIGRATION_FLAG	char = NULL,
	@USERNAME			  		VARCHAR(255),
	@PageNumber 				int,
	@PageSize 					int
AS
BEGIN

	DECLARE @QUERY VARCHAR(MAX)
	DECLARE @DIVISION_COUNT INT
	DECLARE @DEPARTMENT_COUNT INT

	SET @QUERY = 'WITH data AS
								(
									SELECT
										ROW_NUMBER() OVER (ORDER BY S.DOCUMENT_TRANSACTION_ID DESC) as RowNumber,
										S.DOCUMENT_TRANSACTION_ID,
										S.DOCUMENT_CODE,
										S.DOCUMENT_TRANSACTION_NAME,
										S.CLASSIFIED,
										CLSYS.SYSTEM_VALUE AS CLASSIFIED_VAL,
										ISNULL(S.STATUS, ''0'') STATUS,
										SYS.SYSTEM_VALUE STATUS_DISPLAY,
										ISNULL(S.REVISION, 0) REVISION,
						S.NEXT_REVIEW_DATE,
										ISNULL(S.ITEM_CHANGED, '''') ITEM_CHANGED,
										ISNULL(S.REASON, '''') REASON,
										ISNULL(S.REFERENCE_NO, '''') REFERENCE_NO,
										ISNULL(S.SOURCE, '''') SOURCE,
										S.CREATED_DT,
										S.CREATED_BY,
										S.CHANGED_DT,
										S.CHANGED_BY,
										'''' DISTRIBUTION,
										S.APPROVAL_ID APPROVAL_ID,
										S.DOCUMENT_TYPE DOCUMENT_TYPE,
										S.PROCESS_CODE PROCESS_CODE,
										S.COMPANY_CODE COMPANY_CODE,
										S.SECTION_CODE SECTION_CODE,
										ISNULL(S.SECTION_NAME, SEC.SECTION_NAME) SECTION_NAME,
										ISNULL(S.EXTERNAL_FLAG, '''') EXTERNAL_FLAG,
										CAST(S.DOCUMENT_DATE as date) DOCUMENT_DATE,
										ISNULL((SELECT MIN(HS.DOCUMENT_DATE) FROM TB_R_DOCUMENT_HISTORY HS WHERE HS.REVISION = 0 AND HS.DOCUMENT_CODE IN (SELECT LIN.CODE FROM dbo.fn_Document_CodeLineage(S.DOCUMENT_CODE) LIN)), S.DOCUMENT_DATE)  DOCUMENT_REVISION_0_DATE,
										ISNULL(S.FILE_PATH, '''') FILE_PATH,
										ISNULL(S.DELETE_FLAG, 0) DELETE_FLAG,
										ISNULL(S.DEPARTMENT, 0) DEPARTMENT_ID,
										ISNULL(S.DEPARTMENT_CODE, D.DEPARTMENT_CODE) AS DEPARTMENT_CODE,
										ISNULL(S.DEPARTMENT_NAME, D.DEPARTMENT_NAME) AS DEPARTMENT_NAME,
										CAST(YEAR(S.DOCUMENT_DATE) as varchar(4)) DOCUMENT_YEAR,
										S.DIVISION DIVISION,
										ISNULL(S.DIVISION_NAME, DSYS.DIVISION_NAME) DIVISION_NAME,
										'''' IS_APPROVED,
										S.IMPACT_OTHER_FLAG,
										S.LEVEL_CODE,
										S.DOCUMENT_ID,
										S.DOCUMENT_CREATOR,
										DCAT.DOCUMENT_NAME,
										DCAT.DOCUMENT_CODE AS CATEGORY_CODE,
										ISNULL((
											SELECT TOP 1 CSYS.SYSTEM_VALUE
											FROM TB_R_CTRL_DOCUMENT CTRL
											LEFT JOIN TB_M_SYSTEM CSYS
												ON CSYS.SYSTEM_TYPE = ''DOC_CTRL_STATUS'' AND CSYS.SYSTEM_CODE = CTRL.STATUS
											-- the registration of THIS revision (2026-12-09): matched by document number
											-- only, Rev. 1 waiting for approval showed the Rejected registration of Rev. 0.
											-- Old rows without a transaction id fall back to number + revision.
											WHERE (CTRL.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID
												OR (CTRL.DOCUMENT_TRANSACTION_ID IS NULL AND CTRL.DOCUMENT_CODE = S.DOCUMENT_CODE AND CTRL.REVISION = S.REVISION))
											AND ISNULL(CTRL.DELETE_FLAG, 0) = 0
											ORDER BY CTRL.DOCUMENT_CTRL_ID DESC
										), '''') P4D_STATUS_VAL,
										AH.CURRENT_SEQ AS CURRENT_APPROVAL_SEQ,
										(SELECT COUNT(*) FROM TB_R_APPROVAL_D ADT WHERE ADT.APPROVAL_ID = S.APPROVAL_ID) AS TOTAL_APPROVAL_SEQ,
										ISNULL(ADCUR.LABEL, '''') AS CURRENT_APPROVAL_LABEL,
										ISNULL(ADCUR.APPROVER, '''') AS CURRENT_APPROVER,
										ISNULL(APPU.FULL_NAME, ISNULL(ADCUR.APPROVER, '''')) AS CURRENT_APPROVER_NAME
									FROM [dbo].[TB_R_DOCUMENT] S
									LEFT JOIN TB_M_DEPARTMENT D
										ON D.DEPARTMENT_ID = S.DEPARTMENT
									LEFT JOIN TB_M_SECTION SEC
										ON SEC.SECTION_CODE = S.SECTION_CODE AND SEC.DEPARTMENT_CODE = D.DEPARTMENT_CODE AND GETDATE() BETWEEN SEC.VALID_FROM AND SEC.VALID_TO AND SEC.DELETE_FLAG != 1
									LEFT JOIN TB_R_APPROVAL_H AH
										ON AH.APPROVAL_ID = S.APPROVAL_ID
									LEFT JOIN TB_R_APPROVAL_D ADCUR
										ON ADCUR.APPROVAL_ID = AH.APPROVAL_ID AND ADCUR.WORKFLOW_SEQ = AH.CURRENT_SEQ
									LEFT JOIN TB_M_USER APPU
										ON APPU.USERNAME = ADCUR.APPROVER
									LEFT JOIN TB_M_SYSTEM SYS
										on SYS.SYSTEM_TYPE = ''DOC_STATUS''
											AND SYS.SYSTEM_CODE = ISNULL(S.STATUS, ''0'')
									LEFT JOIN TB_M_SYSTEM CLSYS
										on CLSYS.SYSTEM_TYPE = ''CLASSIFIED''
											AND CLSYS.SYSTEM_CODE = ISNULL(S.CLASSIFIED, ''0'')
									LEFT JOIN TB_M_DIVISION DSYS
										on DSYS.DIVISION_CODE = ISNULL(S.DIVISION, ''0'')
									LEFT JOIN TB_M_DOCUMENT DCAT
										on DCAT.DOCUMENT_ID = S.DOCUMENT_ID
									WHERE 1 = 1
									AND ISNULL(S.DELETE_FLAG, 0) = 0'

									IF ISNULL(@DIVISION, '') <> ''
									BEGIN
										SET @QUERY += ' AND D.DIVISION LIKE ''' + REPLACE(@DIVISION , '*', '%') + ''' '
										SET @QUERY += ' '
									END

									IF ISNULL(@DEPARTMENT_ID, '') <> ''
									BEGIN
										SET @QUERY += ' AND D.DEPARTMENT_ID LIKE ''' + REPLACE(@DEPARTMENT_ID , '*', '%') + ''' '
										SET @QUERY += ' '
									END

									IF ISNULL(@DEPARTMENT_CODE, '') <> ''
									BEGIN
										SET @QUERY += ' AND D.DEPARTMENT_CODE LIKE ''' + REPLACE(@DEPARTMENT_CODE , '*', '%') + ''' '
										SET @QUERY += ' '
									END

									IF ISNULL(@DOCUMENT_TRANSACTION_NAME, '') <> ''
									BEGIN
										SET @QUERY += ' AND S.DOCUMENT_TRANSACTION_NAME LIKE ''' + REPLACE(@DOCUMENT_TRANSACTION_NAME , '*', '%') + ''' '
									END

									IF ISNULL(@DOCUMENT_TRANSACTION_ID, '') <> '' --@DOCUMENT_NO IS NOT NULL
									BEGIN
										SET @QUERY += ' AND S.DOCUMENT_TRANSACTION_ID LIKE ''' + REPLACE(@DOCUMENT_TRANSACTION_ID , '*', '%') + ''' '
									END

									IF ISNULL(@DOCUMENT_CODE, '') <> '' --@DOCUMENT_NO IS NOT NULL
									BEGIN
										-- an old number (before a renumbering revision, 2026-11-19) still finds the document
										SET @QUERY += ' AND (S.DOCUMENT_CODE LIKE ''' + REPLACE(REPLACE(@DOCUMENT_CODE, '''', ''''''), '*', '%') + ''''
											+ ' OR (S.PREVIOUS_DOCUMENT_CODE IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.fn_Document_CodeLineage(S.DOCUMENT_CODE) LIN'
											+ ' WHERE LIN.CODE LIKE ''' + REPLACE(REPLACE(@DOCUMENT_CODE, '''', ''''''), '*', '%') + '''))) '
									END

									IF ISNULL(@STATUS, '') <> '' --@DOCUMENT_NO IS NOT NULL
									BEGIN
										SET @QUERY += ' AND (S.STATUS LIKE ''' + REPLACE(@STATUS , '*', '%') + ''') '
									END

									IF ISNULL(@YEAR, '') <> ''  --@YEAR IS NOT NULL
										BEGIN
										SET @QUERY += ' AND YEAR(S.DOCUMENT_DATE) = ''' + REPLACE(@YEAR , '*', '') + ''' '
									END

									IF ISNULL(@USERNAME, '') <> ''  --@YEAR IS NOT NULL
										BEGIN
										SELECT @DIVISION_COUNT = COUNT(DIVISION) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;

										IF @DIVISION_COUNT > 0
										BEGIN
											-- Div Head Related Division (SPR/SIPOCOR Level 2) juga harus bisa
											-- menemukan dokumen ini di grid-nya sendiri supaya bisa Mengetahui -
											-- bukan cuma dokumen milik divisinya sendiri (request Hendra
											-- 2026-08-20, ditemukan saat testing: tanpa ini dokumen tidak
											-- pernah muncul untuk Div Head divisi terkait sama sekali).
											SET @QUERY += ' AND (
												S.DIVISION IN (SELECT DIVISION FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''')
												OR EXISTS (
													SELECT 1 FROM TB_R_DOCUMENT_RELATED_DIVISION RD
													WHERE RD.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID
													AND RD.DIVISION_CODE IN (SELECT DIVISION FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''' AND POSITION_ID = 4)
												)
											) '
										END
									END

									IF ISNULL(@USERNAME, '') <> ''  --@YEAR IS NOT NULL
										BEGIN
										SELECT @DEPARTMENT_COUNT = COUNT(DEPARTMENT_ID) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;

										IF @DEPARTMENT_COUNT > 0
										BEGIN
											SET @QUERY += ' AND S.DEPARTMENT IN (SELECT DEPARTMENT_ID FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''') '
										END
									END

										-- Dokumen hasil Legacy Document Import (SOURCE = 'MIGRATION') sudah
										-- jadi dokumen master (hardcopy sudah berstempel MASTER), bukan
										-- dokumen yang sedang disusun/diproses lewat Document Preparation -
										-- disembunyikan dari grid Index (request Hendra 2026-08-28). Cuma
										-- dipasang di action grid Search itu sendiri, bukan default SP -
										-- lookup lain (preview, download, approval, dst.) yang reuse SP ini
										-- lewat DocumentMaintenanceRepo.Search() harus tetap bisa menemukan
										-- dokumen migrasi.
										IF @EXCLUDE_MIGRATION_FLAG = '1'
										BEGIN
											SET @QUERY += ' AND ISNULL(S.SOURCE, '''') <> ''MIGRATION'' '
										END

										IF @NOT_EXIST_FLAG = '1'
										BEGIN
											SET @QUERY += ' AND NOT EXISTS (
															SELECT 1
															FROM TB_R_CTRL_DOCUMENT ctrl
															WHERE ctrl.DOCUMENT_CODE = S.DOCUMENT_CODE
															AND ctrl.DELETE_FLAG = ''0'' AND ctrl.OPERATION_TYPE = ''1''
														)';
										END

										IF @REVISION_ALLOWAL_FLAG = '1'
										BEGIN
											-- Phase (Jul 2026): Published (''5'') documents are current/effective too, same
											-- as Approved (''1'') - both are revisable. A revision may only be picked here
											-- once its P4D control entry reached a final QMS decision: Accepted (''2''),
											-- Rejected (''3''), or Sent / Partially Sent (''5'' / ''6''), which come after
											-- Accepted when QMS distributes the document. A document still Draft (''0'') or
											-- Checking (''1'') in P4D is not eligible, even though TB_R_DOCUMENT itself
											-- still shows Approved/Published. (2026-11-13: Sent / Partially Sent used to be
											-- left out, so no distributed document could be revised.)
											SET @QUERY += ' AND S.STATUS IN (''1'', ''5'') '
											SET @QUERY += ' AND EXISTS (
															SELECT 1
															FROM TB_R_CTRL_DOCUMENT ctrl
															WHERE ctrl.DOCUMENT_CODE = S.DOCUMENT_CODE
															AND ISNULL(ctrl.DELETE_FLAG, 0) = 0 AND ctrl.OPERATION_TYPE = 1
															AND ctrl.STATUS IN (2, 3, 5, 6)
														)';
										END

	SET @QUERY += '
								)
								SELECT * FROM data
								WHERE 1 = 1 '

	IF (@PageSize IS NOT NULL AND @PageNumber IS NOT NULL)
	BEGIN
		SET @QUERY += ' AND RowNumber > '+ CAST((@PageSize * (@PageNumber - 1)) AS VARCHAR) +' AND RowNumber <= ' +CAST(@PageSize + (@PageSize * (@PageNumber - 1)) AS VARCHAR);
	END

	EXEC(@QUERY)

END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaintenance_SupersedeRevision]
	@DOCUMENT_TRANSACTION_ID	INT,		-- id revisi yang baru saja selesai disetujui
	@LOGIN_USER					VARCHAR(255),
	@RETURN_MSG					VARCHAR(MAX) OUTPUT
AS
BEGIN TRY
	DECLARE @DOCUMENT_CODE VARCHAR(50), @PREV_TRANSACTION_ID INT, @PREVIOUS_CODE VARCHAR(50);

	-- PREVIOUS_DOCUMENT_CODE: a revision that got a new number replaces the row of its old number
	-- (Organization Change tahap 3, 2026-11-19)
	SELECT @DOCUMENT_CODE = DOCUMENT_CODE, @PREVIOUS_CODE = PREVIOUS_DOCUMENT_CODE
	FROM TB_R_DOCUMENT
	WHERE DOCUMENT_TRANSACTION_ID = @DOCUMENT_TRANSACTION_ID;

	IF @DOCUMENT_CODE IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document not found';
		RETURN 0;
	END

	-- Phase 1 (document lifecycle labels, Jul 2026): STATUS '5' (Published/Effective) is a
	-- terminal state reached AFTER '1' (Approved) once fully distributed - a previous
	-- revision sitting at '5' still needs to be superseded/archived here, same as '1'.
	SELECT TOP 1 @PREV_TRANSACTION_ID = DOCUMENT_TRANSACTION_ID
	FROM TB_R_DOCUMENT
	WHERE (DOCUMENT_CODE = @DOCUMENT_CODE OR (@PREVIOUS_CODE IS NOT NULL AND DOCUMENT_CODE = @PREVIOUS_CODE))
	  AND DOCUMENT_TRANSACTION_ID <> @DOCUMENT_TRANSACTION_ID
	  AND STATUS IN ('1', '5')
	-- a correction of a revision rejected in P4D replaces the row with the same revision number (2026-12-10)
	ORDER BY CASE WHEN DOCUMENT_CODE = @DOCUMENT_CODE THEN 0 ELSE 1 END, REVISION DESC, DOCUMENT_TRANSACTION_ID DESC;

	IF @PREV_TRANSACTION_ID IS NOT NULL
	BEGIN
		INSERT INTO [dbo].[TB_R_DOCUMENT_HISTORY]
           ([DOCUMENT_CODE]
           ,[DOCUMENT_TRANSACTION_ID]
           ,[DOCUMENT_TRANSACTION_NAME]
           ,[DOCUMENT_TYPE]
           ,[PROCESS_CODE]
           ,[COMPANY_CODE]
           ,[SECTION_CODE]
           ,[SECTION_NAME]
           ,[ITEM_CHANGED]
           ,[REASON]
           ,[EXTERNAL_FLAG]
           ,[REFERENCE_NO]
           ,[SOURCE]
           ,[DOCUMENT_DATE]
           ,[FILE_PATH]
           ,[STATUS]
           ,[REVISION]
           ,[APPROVAL_ID]
           ,[LEVEL_CODE]
           ,[DOCUMENT_ID]
           ,[DIVISION]
           ,[DIVISION_NAME]
           ,[DEPARTMENT]
           ,[DEPARTMENT_CODE]
           ,[DEPARTMENT_NAME]
           ,[CLASSIFIED]
           ,[CREATED_BY]
           ,[CREATED_DT]
           ,[CHANGED_BY]
           ,[CHANGED_DT]
           ,[DOCUMENT_CREATOR]
           ,[PREVIOUS_DOCUMENT_CODE])
		SELECT [DOCUMENT_CODE]
			   ,[DOCUMENT_TRANSACTION_ID]
			   ,[DOCUMENT_TRANSACTION_NAME]
			   ,[DOCUMENT_TYPE]
			   ,[PROCESS_CODE]
			   ,[COMPANY_CODE]
			   ,[SECTION_CODE]
			   ,[SECTION_NAME]
			   ,[ITEM_CHANGED]
			   ,[REASON]
			   ,[EXTERNAL_FLAG]
			   ,[REFERENCE_NO]
			   ,[SOURCE]
			   ,[DOCUMENT_DATE]
			   ,[FILE_PATH]
			   ,'4' -- OBSOLETE, dipaksa terlepas dari STATUS asal (bisa '1' APPROVED atau '5' PUBLISHED)
			   ,[REVISION]
			   ,[APPROVAL_ID]
			   ,[LEVEL_CODE]
			   ,[DOCUMENT_ID]
				 ,[DIVISION]
				 ,[DIVISION_NAME]
				 ,[DEPARTMENT]
				 ,[DEPARTMENT_CODE]
				 ,[DEPARTMENT_NAME]
				 ,[CLASSIFIED]
			   ,[CREATED_BY]
			   ,[CREATED_DT]
			   ,@LOGIN_USER
			   ,GETDATE()
			   ,[DOCUMENT_CREATOR]
			   ,[PREVIOUS_DOCUMENT_CODE]
		FROM TB_R_DOCUMENT
		WHERE DOCUMENT_TRANSACTION_ID = @PREV_TRANSACTION_ID;

		-- Stamp Layout tahap 3 (2026-11-11): revisi baru mewarisi posisi stempel revisi lama.
		-- Saat Accept di Document Registration QMS cukup memastikan posisinya masih cocok.
		IF OBJECT_ID('dbo.TB_R_DOCUMENT_STAMP_LAYOUT', 'U') IS NOT NULL
			AND EXISTS (SELECT 1 FROM dbo.TB_R_DOCUMENT_STAMP_LAYOUT WHERE DOCUMENT_TRANSACTION_ID = @PREV_TRANSACTION_ID)
			AND NOT EXISTS (SELECT 1 FROM dbo.TB_R_DOCUMENT_STAMP_LAYOUT WHERE DOCUMENT_TRANSACTION_ID = @DOCUMENT_TRANSACTION_ID)
		BEGIN
			DECLARE @NEW_REVISION INT, @PREV_REVISION INT, @INHERIT_SOURCE VARCHAR(20);
			SELECT @NEW_REVISION = ISNULL(REVISION, 0) FROM TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @DOCUMENT_TRANSACTION_ID;
			SELECT @PREV_REVISION = ISNULL(REVISION, 0) FROM TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @PREV_TRANSACTION_ID;
			SELECT TOP 1 @INHERIT_SOURCE = SOURCE FROM dbo.TB_R_DOCUMENT_STAMP_LAYOUT
			WHERE DOCUMENT_TRANSACTION_ID = @PREV_TRANSACTION_ID ORDER BY CASE SOURCE WHEN 'CUSTOM' THEN 0 ELSE 1 END;

			INSERT INTO dbo.TB_R_DOCUMENT_STAMP_LAYOUT
				(DOCUMENT_TRANSACTION_ID, REVISION, STAMP_TYPE, ORIENTATION, POS_X, POS_Y, WIDTH_PCT, ROTATION, SOURCE, CREATED_BY, CREATED_DT)
			SELECT @DOCUMENT_TRANSACTION_ID, @NEW_REVISION, STAMP_TYPE, ORIENTATION, POS_X, POS_Y, WIDTH_PCT, ROTATION, SOURCE, @LOGIN_USER, GETDATE()
			FROM dbo.TB_R_DOCUMENT_STAMP_LAYOUT
			WHERE DOCUMENT_TRANSACTION_ID = @PREV_TRANSACTION_ID
			  -- Tahap 4: posisi khusus halaman tidak diwariskan (isi halaman revisi baru berbeda).
			  AND PAGE_NO IS NULL;

			INSERT INTO dbo.TB_R_DOCUMENT_STAMP_LAYOUT_LOG
				(DOCUMENT_TRANSACTION_ID, REVISION, ACTION, SOURCE, POSITIONS, REASON, CREATED_BY, CREATED_DT)
			VALUES (@DOCUMENT_TRANSACTION_ID, @NEW_REVISION, 'INHERIT', ISNULL(@INHERIT_SOURCE, 'CUSTOM'), NULL,
				'From Rev.' + RIGHT('0' + CAST(@PREV_REVISION AS VARCHAR(10)), 2), @LOGIN_USER, GETDATE());
		END

		-- The new revision stays in the folder / master binder of the old one (2026-11-15):
		-- before, a revised document dropped back to "All Documents".
		UPDATE N
		SET N.FOLDER_ID = P.FOLDER_ID
		FROM TB_R_DOCUMENT N
		JOIN TB_R_DOCUMENT P ON P.DOCUMENT_TRANSACTION_ID = @PREV_TRANSACTION_ID
		WHERE N.DOCUMENT_TRANSACTION_ID = @DOCUMENT_TRANSACTION_ID
		  AND N.FOLDER_ID IS NULL AND P.FOLDER_ID IS NOT NULL;

		DELETE FROM TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @PREV_TRANSACTION_ID;

		-- Retire registrasi P4D dokumen lama DI SINI (bukan lagi saat revisi
		-- dibuat, lihat sp_DocumentMaintenance_Insert) - dokumen lama baru
		-- benar-benar berhenti jadi versi resmi sekarang (revisi barunya baru
		-- saja disetujui penuh), jadi baru sekarang wajar hilang dari grid P4D
		-- Maintenance. Selama revisi masih Draft/pending approval, dokumen lama
		-- tetap terdaftar & terlihat di P4D seperti seharusnya (request Hendra
		-- 2026-08-16, ditemukan lewat pengujian).
		UPDATE [dbo].[TB_R_CTRL_DOCUMENT]
		SET DELETE_FLAG = '1',
			CHANGED_BY = @LOGIN_USER,
			CHANGED_DT = GETDATE()
		WHERE DOCUMENT_TRANSACTION_ID = @PREV_TRANSACTION_ID
			AND ISNULL(DELETE_FLAG, 0) = 0;
	END

	SET @RETURN_MSG = 'OK';
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() + ': ' + ERROR_MESSAGE() + ', at line = ' + CAST(ERROR_LINE() AS VARCHAR);
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaster_Insert]
	@DOCUMENT_CODE 			VARCHAR(5),
	@DOCUMENT_NAME 			VARCHAR(255),
	@LEVEL 							INT,
	@FILE_PATH					VARCHAR(255),
	@REVIEW_CYCLE_MONTHS			INT = NULL,
	@LOGIN_USER 				VARCHAR(255),
	@RETURN_MSG 				VARCHAR(MAX) OUTPUT
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT,
					@LOCATION VARCHAR(255) = 'sp_DocumentMaster_Insert';

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Document Master', 'Insert', @LOCATION, @LOGIN_USER

	IF @DOCUMENT_CODE IS NULL OR LEN(@DOCUMENT_CODE) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Code should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @DOCUMENT_NAME IS NULL OR LEN(@DOCUMENT_NAME) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Name should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @LEVEL IS NULL OR LEN(@LEVEL) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Level should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	-- FILE_PATH (attachment generik lama) sudah tidak wajib diisi lewat form ini -
	-- file master template pengesahan sekarang disimpan langsung ke
	-- wwwroot/document/Template/{CODE}.xls(x) oleh DocumentMasterController,
	-- terpisah dari kolom ini (request Hendra 2026-08-19).

	-- a code is unique among the active categories
	IF EXISTS (SELECT TOP 1 1 FROM [dbo].[TB_M_DOCUMENT]
 	WHERE [DOCUMENT_CODE] = @DOCUMENT_CODE
	AND [DELETE_FLAG] = 0)
	BEGIN
 			SET @RETURN_MSG = 'ERROR: There is already an active Document Category with code ' + @DOCUMENT_CODE;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
			RETURN 0;
 	END

	INSERT INTO [dbo].[TB_M_DOCUMENT] (
		DOCUMENT_CODE,
		DOCUMENT_NAME,
		[LEVEL],
		FILE_PATH,
		REVIEW_CYCLE_MONTHS,
		CREATED_DT,
		CREATED_BY,
		CHANGED_DT,
		CHANGED_BY
	) VALUES (
		@DOCUMENT_CODE,
		@DOCUMENT_NAME,
		@LEVEL,
		@FILE_PATH,
		@REVIEW_CYCLE_MONTHS,
		GETDATE(),
		@LOGIN_USER,
		GETDATE(),
		@LOGIN_USER
	)

	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaster_Search]
	@DOCUMENT_CODE  	VARCHAR(5),
	@DOCUMENT_NAME		VARCHAR(255),
	@LEVEL  					INT,
	@PageNumber 			int,
	@PageSize 				int
AS
BEGIN

	DECLARE @QUERY VARCHAR(MAX)

	SET @QUERY = 'WITH data AS
								(
									SELECT
										ROW_NUMBER() OVER (ORDER BY D.DOCUMENT_CODE ASC) as RowNumber,
										D.DOCUMENT_ID,
										D.DOCUMENT_CODE,
										D.DOCUMENT_NAME,
										D.LEVEL,
										S.SYSTEM_VALUE AS LEVEL_VAL,
										D.FILE_PATH,
										D.REVIEW_CYCLE_MONTHS,
										D.CREATED_DT,
										D.CREATED_BY,
										D.CHANGED_DT,
										D.CHANGED_BY
									FROM [dbo].[TB_M_DOCUMENT] D
									LEFT JOIN [dbo].[TB_M_SYSTEM] S ON S.SYSTEM_TYPE = ''LEVEL_CODE'' AND S.SYSTEM_CODE = D.LEVEL
									WHERE 1 = 1
									AND D.DELETE_FLAG = 0'

									IF @DOCUMENT_CODE IS NOT NULL
									BEGIN
										SET @QUERY += ' AND D.DOCUMENT_CODE LIKE ''' + REPLACE(@DOCUMENT_CODE , '*', '%') + ''' '
									END

									IF @DOCUMENT_NAME IS NOT NULL
									BEGIN
										SET @QUERY += ' AND D.DOCUMENT_NAME LIKE ''' + REPLACE(@DOCUMENT_NAME , '*', '%') + ''' '
									END

									IF @LEVEL IS NOT NULL
										BEGIN
										SET @QUERY += ' AND D.LEVEL LIKE ''' + REPLACE(@LEVEL , '*', '%') + ''' '
									END

	SET @QUERY += '
								)
								SELECT * FROM data
								WHERE 1 = 1 '

	IF (@PageSize IS NOT NULL AND @PageNumber IS NOT NULL)
	BEGIN
		SET @QUERY += ' AND RowNumber > '+ CAST((@PageSize * (@PageNumber - 1)) AS VARCHAR) +' AND RowNumber <= ' +CAST(@PageSize + (@PageSize * (@PageNumber - 1)) AS VARCHAR);
	END

	EXEC(@QUERY)

END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- Grid Document Category: semua kategori, termasuk yang nonaktif. Request Hendra
-- 2026-11-07. Terpisah dari sp_DocumentMaster_Search, yang dipakai banyak layar dan
-- harus tetap hanya mengembalikan kategori aktif.
-- 2026-11-09: kategori yang di-Delete (DELETE_FLAG = 2) tidak ditampilkan; IS_USED
-- menandai kategori yang sudah dipakai, sehingga hanya bisa di-Deactivate (lihat
-- sp_DocumentMaster_Remove untuk daftar pemakaian yang sama).
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaster_SearchWithStatus]
AS
BEGIN
	SET NOCOUNT ON;

	SELECT
		D.DOCUMENT_ID,
		D.DOCUMENT_CODE,
		D.DOCUMENT_NAME,
		D.LEVEL,
		S.SYSTEM_VALUE AS LEVEL_VAL,
		D.FILE_PATH,
		D.REVIEW_CYCLE_MONTHS,
		ISNULL(D.DELETE_FLAG, 0) AS DELETE_FLAG,
		D.CREATED_DT,
		D.CREATED_BY,
		D.CHANGED_DT,
		D.CHANGED_BY,
		CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_R_DOCUMENT X WHERE X.DOCUMENT_ID = D.DOCUMENT_ID)
			   OR EXISTS (SELECT 1 FROM dbo.TB_R_DOCUMENT_HISTORY X WHERE X.DOCUMENT_ID = D.DOCUMENT_ID)
			   OR EXISTS (SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_H X WHERE X.DOCUMENT_ID = D.DOCUMENT_ID)
			   OR EXISTS (SELECT 1 FROM dbo.TB_M_EXCEL_TEMPLATE X WHERE X.DOCUMENT_ID = D.DOCUMENT_ID)
			 THEN 1 ELSE 0 END AS IS_USED
	FROM dbo.TB_M_DOCUMENT D
	LEFT JOIN dbo.TB_M_SYSTEM S ON S.SYSTEM_TYPE = 'LEVEL_CODE' AND S.SYSTEM_CODE = D.LEVEL
	WHERE ISNULL(D.DELETE_FLAG, 0) <> 2
	ORDER BY ISNULL(D.DELETE_FLAG, 0), D.LEVEL, D.DOCUMENT_CODE;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaster_Update]
	@DOCUMENT_ID				INT,
	@DOCUMENT_CODE 			VARCHAR(5),
	@DOCUMENT_NAME 			VARCHAR(255),
	@LEVEL 							INT,
	@FILE_PATH					VARCHAR(255),
	@REVIEW_CYCLE_MONTHS			INT = NULL,
	@LOGIN_USER 				VARCHAR(255),
	@RETURN_MSG 				VARCHAR(MAX) OUTPUT
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT,
					@LOCATION VARCHAR(255) = 'sp_DocumentMaster_Update';

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Document Master', 'Update', @LOCATION, @LOGIN_USER

	IF @DOCUMENT_CODE IS NULL OR LEN(@DOCUMENT_CODE) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Code should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @DOCUMENT_NAME IS NULL OR LEN(@DOCUMENT_NAME) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Name should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @LEVEL IS NULL OR LEN(@LEVEL) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Level should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	-- FILE_PATH (attachment generik lama) sudah tidak wajib diisi lewat form ini -
	-- file master template pengesahan sekarang disimpan langsung ke
	-- wwwroot/document/Template/{CODE}.xls(x) oleh DocumentMasterController,
	-- terpisah dari kolom ini (request Hendra 2026-08-19).

	-- a code is unique among the active categories
	IF EXISTS (SELECT 1 FROM dbo.TB_M_DOCUMENT O JOIN dbo.TB_M_DOCUMENT C ON C.DOCUMENT_ID = @DOCUMENT_ID
	           WHERE O.DOCUMENT_ID <> @DOCUMENT_ID AND O.DOCUMENT_CODE = @DOCUMENT_CODE
	             AND O.DELETE_FLAG = 0 AND ISNULL(C.DELETE_FLAG, 0) = 0)
	BEGIN
		SET @RETURN_MSG = 'ERROR: There is already an active Document Category with code ' + @DOCUMENT_CODE;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	UPDATE [dbo].[TB_M_DOCUMENT]
	SET DOCUMENT_CODE = @DOCUMENT_CODE,
			DOCUMENT_NAME = @DOCUMENT_NAME,
			[LEVEL]= @LEVEL,
			FILE_PATH = ISNULL(@FILE_PATH, FILE_PATH),
			REVIEW_CYCLE_MONTHS = @REVIEW_CYCLE_MONTHS,
			CHANGED_DT = GETDATE(),
			CHANGED_BY = @LOGIN_USER
	WHERE DOCUMENT_ID = @DOCUMENT_ID

	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- Master List matrix (form QCD/FR-QMS-00/004, 2026-11-19): the valid documents of the
-- register with their revision dates and full distribution history, one matrix per
-- owning department. Four result sets, read by MasterListMatrixService:
--   1. documents      the current, valid (Approved / Published) row of each document
--   2. revisions      every revision of those documents (current + TB_R_DOCUMENT_HISTORY)
--   3. distributions  every copy sent (STATUS 1), with the revision it belonged to
--   4. divisions      the active divisions = the distribution columns
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMasterlist_Matrix]
    @DIVISION         VARCHAR(50) = NULL,   -- owning division (NULL = all)
    @DEPARTMENT_CODE  VARCHAR(50) = NULL    -- owning department (NULL = all)
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        D.DOCUMENT_TRANSACTION_ID,
        D.DOCUMENT_CODE,
        D.DOCUMENT_TRANSACTION_NAME,
        DCAT.DOCUMENT_CODE AS CATEGORY_CODE,
        DCAT.LEVEL AS CATEGORY_LEVEL,   -- Level 1-2 = company-wide sheet (2026-11-19)
        D.CLASSIFIED,
        ISNULL(D.REVISION, 0) AS REVISION,
        D.DOCUMENT_DATE,
        D.STATUS,
        D.DIVISION,
        ISNULL(D.DIVISION_NAME, DSYS.DIVISION_NAME) AS DIVISION_NAME,
        ISNULL(D.DEPARTMENT_CODE, DEP.DEPARTMENT_CODE) AS DEPARTMENT_CODE,
        ISNULL(D.DEPARTMENT_NAME, DEP.DEPARTMENT_NAME) AS DEPARTMENT_NAME,
        -- older numbers of a document renumbered at a revision (2026-11-19), newest first
        CASE WHEN D.PREVIOUS_DOCUMENT_CODE IS NULL THEN NULL ELSE
            (SELECT STRING_AGG(LIN.CODE, ', ') WITHIN GROUP (ORDER BY LIN.DEPTH) FROM dbo.fn_Document_CodeLineage(D.DOCUMENT_CODE) LIN WHERE LIN.DEPTH > 0) END AS OLD_CODES
    INTO #DOC
    FROM [dbo].[TB_R_DOCUMENT] D
    LEFT JOIN [dbo].[TB_M_DEPARTMENT] DEP ON DEP.DEPARTMENT_ID = D.DEPARTMENT
    LEFT JOIN [dbo].[TB_M_DIVISION] DSYS ON DSYS.DIVISION_CODE = D.DIVISION
    LEFT JOIN [dbo].[TB_M_DOCUMENT] DCAT ON DCAT.DOCUMENT_ID = D.DOCUMENT_ID
    WHERE ISNULL(D.DELETE_FLAG, 0) = 0
      AND D.STATUS IN ('1', '5')
      AND D.DOCUMENT_CODE IS NOT NULL
      AND (@DIVISION IS NULL OR D.DIVISION = @DIVISION)
      AND (@DEPARTMENT_CODE IS NULL OR ISNULL(D.DEPARTMENT_CODE, DEP.DEPARTMENT_CODE) = @DEPARTMENT_CODE);

    -- every number of each document (its own + the numbers it had before a renumbering)
    SELECT X.DOCUMENT_CODE AS CUR_CODE, LIN.CODE
    INTO #LIN
    FROM #DOC X CROSS APPLY dbo.fn_Document_CodeLineage(X.DOCUMENT_CODE) LIN;

    -- 1. documents
    SELECT * FROM #DOC ORDER BY DIVISION, DEPARTMENT_CODE, DOCUMENT_CODE;

    -- 2. revisions: the current one first, so it wins when history repeats a number
    SELECT DOCUMENT_CODE, REVISION, DOCUMENT_DATE, ITEM_CHANGED, REASON, IS_CURRENT
    FROM (
        SELECT D.DOCUMENT_CODE, ISNULL(D.REVISION, 0) AS REVISION, D.DOCUMENT_DATE,
               D.ITEM_CHANGED, D.REASON, 1 AS IS_CURRENT
        FROM [dbo].[TB_R_DOCUMENT] D
        JOIN #DOC X ON X.DOCUMENT_TRANSACTION_ID = D.DOCUMENT_TRANSACTION_ID
        UNION ALL
        SELECT L.CUR_CODE, ISNULL(H.REVISION, 0), H.DOCUMENT_DATE,
               H.ITEM_CHANGED, H.REASON, 0
        FROM [dbo].[TB_R_DOCUMENT_HISTORY] H
        JOIN #LIN L ON L.CODE = H.DOCUMENT_CODE
    ) R
    ORDER BY DOCUMENT_CODE, REVISION, IS_CURRENT DESC;

    -- 3. distributions: copies of the current revision and of every superseded one
    --    (a superseded revision keeps its DOCUMENT_TRANSACTION_ID in the history table)
    SELECT T.DOCUMENT_CODE, T.REVISION,
           DD.DIVISION, ISNULL(DD.DEPARTMENT_CODE, DEP.DEPARTMENT_CODE) AS DEPARTMENT_CODE,
           DD.DISTRIBUTION_DATE
    FROM [dbo].[TB_R_DOCUMENT_DISTRIBUTION] DD
    JOIN (
        SELECT DOCUMENT_TRANSACTION_ID, DOCUMENT_CODE, REVISION FROM #DOC
        UNION
        SELECT H.DOCUMENT_TRANSACTION_ID, L.CUR_CODE, ISNULL(H.REVISION, 0)
        FROM [dbo].[TB_R_DOCUMENT_HISTORY] H
        JOIN #LIN L ON L.CODE = H.DOCUMENT_CODE
        WHERE H.DOCUMENT_TRANSACTION_ID IS NOT NULL
    ) T ON T.DOCUMENT_TRANSACTION_ID = DD.DOCUMENT_TRANSACTION_ID
    LEFT JOIN [dbo].[TB_M_DEPARTMENT] DEP ON DEP.DEPARTMENT_ID = DD.DEPARTMENT_ID
    WHERE DD.STATUS = '1'
    ORDER BY T.DOCUMENT_CODE, T.REVISION, DD.DISTRIBUTION_DATE, DEPARTMENT_CODE;

    -- 4. divisions (distribution columns)
    SELECT DIVISION_CODE, DIVISION_NAME
    FROM [dbo].[TB_M_DIVISION]
    WHERE ISNULL(DELETE_FLAG, '0') = '0';

    DROP TABLE #LIN;
    DROP TABLE #DOC;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- Mengaktifkan lagi data master yang dinonaktifkan. Request Hendra 2026-11-07.
-- Ditolak kalau sudah ada data aktif dengan kode yang sama, atau induknya
-- (Division untuk Department, Department untuk Section) masih nonaktif. Induk yang
-- sudah tidak ada di tabel tidak menghalangi: 15 Department lama seperti itu.
CREATE OR ALTER PROCEDURE [dbo].[sp_MasterData_Activate]
	@ENTITY			VARCHAR(20),
	@ID				INT,
	@LOGIN_USER		VARCHAR(255),
	@RETURN_MSG		VARCHAR(MAX) OUTPUT
AS
BEGIN TRY
	SET NOCOUNT ON;

	DECLARE @PROCESS_ID BIGINT,
			@LOCATION VARCHAR(255) = 'sp_MasterData_Activate',
			@CODE VARCHAR(255),
			@PARENT VARCHAR(255);

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Master Data', 'Activate', @LOCATION, @LOGIN_USER;

	IF @ENTITY = 'DEPARTMENT'
	BEGIN
		SELECT @CODE = DEPARTMENT_CODE, @PARENT = DIVISION FROM dbo.TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @ID AND ISNULL(DELETE_FLAG, 0) <> 2;
		IF EXISTS (SELECT 1 FROM dbo.TB_M_DEPARTMENT WHERE DEPARTMENT_CODE = @CODE AND ISNULL(DELETE_FLAG, 0) = 0 AND DEPARTMENT_ID <> @ID)
			SET @RETURN_MSG = 'ERROR: An active Department already uses code ' + @CODE + '.';
		ELSE IF EXISTS (SELECT 1 FROM dbo.TB_M_DIVISION WHERE DIVISION_CODE = @PARENT) AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_DIVISION WHERE DIVISION_CODE = @PARENT AND ISNULL(DELETE_FLAG, 0) = 0)
			SET @RETURN_MSG = 'ERROR: Activate Division ' + ISNULL(@PARENT, '-') + ' before Department ' + @CODE + '.';
		ELSE
			UPDATE dbo.TB_M_DEPARTMENT SET DELETE_FLAG = 0, CHANGED_DT = GETDATE(), CHANGED_BY = @LOGIN_USER WHERE DEPARTMENT_ID = @ID;
	END
	ELSE IF @ENTITY = 'DIVISION'
	BEGIN
		SELECT @CODE = DIVISION_CODE FROM dbo.TB_M_DIVISION WHERE DIVISION_ID = @ID AND ISNULL(DELETE_FLAG, 0) <> 2;
		IF EXISTS (SELECT 1 FROM dbo.TB_M_DIVISION WHERE DIVISION_CODE = @CODE AND ISNULL(DELETE_FLAG, 0) = 0 AND DIVISION_ID <> @ID)
			SET @RETURN_MSG = 'ERROR: An active Division already uses code ' + @CODE + '.';
		ELSE
			UPDATE dbo.TB_M_DIVISION SET DELETE_FLAG = 0, CHANGED_DT = GETDATE(), CHANGED_BY = @LOGIN_USER WHERE DIVISION_ID = @ID;
	END
	ELSE IF @ENTITY = 'SECTION'
	BEGIN
		SELECT @CODE = SECTION_CODE, @PARENT = DEPARTMENT_CODE FROM dbo.TB_M_SECTION WHERE SECTION_ID = @ID AND ISNULL(DELETE_FLAG, 0) <> 2;
		IF EXISTS (SELECT 1 FROM dbo.TB_M_SECTION WHERE SECTION_CODE = @CODE AND DEPARTMENT_CODE = @PARENT AND ISNULL(DELETE_FLAG, 0) = 0 AND SECTION_ID <> @ID)
			SET @RETURN_MSG = 'ERROR: An active Section already uses code ' + @CODE + ' in Department ' + @PARENT + '.';
		ELSE IF EXISTS (SELECT 1 FROM dbo.TB_M_DEPARTMENT WHERE DEPARTMENT_CODE = @PARENT) AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_DEPARTMENT WHERE DEPARTMENT_CODE = @PARENT AND ISNULL(DELETE_FLAG, 0) = 0)
			SET @RETURN_MSG = 'ERROR: Activate Department ' + ISNULL(@PARENT, '-') + ' before Section ' + @CODE + '.';
		ELSE
			UPDATE dbo.TB_M_SECTION SET DELETE_FLAG = 0, CHANGED_DT = GETDATE(), CHANGED_BY = @LOGIN_USER WHERE SECTION_ID = @ID;
	END
	ELSE IF @ENTITY = 'POSITION'
	BEGIN
		SELECT @CODE = POSITION_NAME FROM dbo.TB_M_POSITION WHERE POSITION_ID = @ID;
		IF EXISTS (SELECT 1 FROM dbo.TB_M_POSITION WHERE POSITION_NAME = @CODE AND ISNULL(DELETE_FLAG, 0) = 0 AND POSITION_ID <> @ID)
			SET @RETURN_MSG = 'ERROR: An active Position already uses the name ' + @CODE + '.';
		ELSE
			UPDATE dbo.TB_M_POSITION SET DELETE_FLAG = 0, CHANGED_DT = GETDATE(), CHANGED_BY = @LOGIN_USER WHERE POSITION_ID = @ID;
	END
	ELSE IF @ENTITY = 'DOCUMENT'
	BEGIN
		-- DELETE_FLAG = 2 = Deleted (sp_DocumentMaster_Remove): tidak bisa diaktifkan lagi.
		SELECT @CODE = DOCUMENT_CODE FROM dbo.TB_M_DOCUMENT WHERE DOCUMENT_ID = @ID AND ISNULL(DELETE_FLAG, 0) <> 2;
		IF @CODE IS NULL
			SET @RETURN_MSG = 'ERROR: Data not found. It may have been removed - refresh the page.';
		ELSE IF EXISTS (SELECT 1 FROM dbo.TB_M_DOCUMENT WHERE DOCUMENT_CODE = @CODE AND ISNULL(DELETE_FLAG, 0) = 0 AND DOCUMENT_ID <> @ID)
			SET @RETURN_MSG = 'ERROR: An active Document Category already uses code ' + @CODE + '.';
		ELSE
			UPDATE dbo.TB_M_DOCUMENT SET DELETE_FLAG = 0, CHANGED_DT = GETDATE(), CHANGED_BY = @LOGIN_USER WHERE DOCUMENT_ID = @ID;
	END
	ELSE
		SET @RETURN_MSG = 'ERROR: Unknown master data type.';

	IF @RETURN_MSG IS NULL AND @CODE IS NULL
		SET @RETURN_MSG = 'ERROR: Data not found. It may have been removed - refresh the page.';

	IF @RETURN_MSG IS NOT NULL
	BEGIN
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER;
		RETURN 0;
	END

	SET @RETURN_MSG = 'Successfully activated';
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @LOGIN_USER;
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() + ': ' + ERROR_MESSAGE() + ', at line = ' + CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER;
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_P4DMaintenance_Search]
	@DOCUMENT_CTRL_ID 	INT,
	@DOCUMENT_TRANSACTION_ID 	INT,
	@DOCUMENT_CODE 	VARCHAR(255),
	@DOCUMENT_NAME 	VARCHAR(255),
	@DIVISION 	VARCHAR(50),
	@DEPARTMENT_ID  	INT,
	@DEPARTMENT_CODE  	VARCHAR(5),
	@YEAR		VARCHAR(4),
	@OPERATION_TYPE			INT,
	@STATUS							VARCHAR(50),
	@USERNAME						VARCHAR(255),
	@PageNumber 				int,
	@PageSize 					int,
	@DOCUMENT_STATUS		VARCHAR(10) = NULL		-- filter di TB_R_DOCUMENT.STATUS (dokumen master, mis. '5'=Published/fully acknowledged),
													-- beda dari @STATUS yang filter TB_R_CTRL_DOCUMENT.STATUS (status registrasi/distribusi P4D)
AS
BEGIN

	DECLARE @QUERY VARCHAR(MAX)
	DECLARE @DIVISION_COUNT INT
	DECLARE @DIVISION_IAD_COUNT INT
	DECLARE @DEPARTMENT_COUNT INT
	
		-- Document Control = role DOC-CONTROL or DMS-ADMIN (2026-11-17, was the department flag per division).
	SET @DIVISION_IAD_COUNT = CAST(dbo.fn_User_IsDocumentControl(@USERNAME) AS INT);

		-- Role Admin (DMS-ADMIN) selalu punya akses lintas department/division
		-- penuh di sini, terlepas dari department/division akun itu sendiri -
		-- sebelumnya seorang Admin yang kebetulan bukan anggota division QMS
		-- (mis. dms.admin di QCV) tidak bisa memproses P4D department lain sama
		-- sekali (request Hendra 2026-08-17).
		IF EXISTS (SELECT 1 FROM TB_M_USER WHERE USERNAME = @USERNAME AND ROLE_ID = 'DMS-ADMIN')
		BEGIN
			SET @DIVISION_IAD_COUNT = 1;
		END

	SET @QUERY = 'WITH data AS 
								(
									SELECT 
										ROW_NUMBER() OVER (ORDER BY S.CHANGED_DT DESC) as RowNumber, 
										S.DOCUMENT_CTRL_ID,
										S.DOCUMENT_CODE,
										S.DOCUMENT_NAME,
										ISNULL(S.DEPARTMENT_NAME, D.DEPARTMENT_NAME) AS DEPARTMENT_NAME,
-- 										UD.DEPARTMENT_NAME AS CREATOR_DEPARTMENT_NAME,
										DOC.CLASSIFIED,
										CLSYS.SYSTEM_VALUE AS CLASSIFIED_VAL,
										S.STATUS,
										ISNULL(A.SYSTEM_VALUE, '''') STATUS_VAL,
										ISNULL(S.REVISION, 0) REVISION,
										ISNULL(S.ITEM_CHANGED, '''') ITEM_CHANGED,
										ISNULL(S.REASON, '''') REASON,
										ISNULL(S.REFERENCE_NO, '''') REFERENCE_NO,
										ISNULL(S.SOURCE, '''') SOURCE,
										S.CREATED_DT,
										S.CREATED_BY,
										S.CHANGED_DT,
										S.CHANGED_BY,
										'''' DISTRIBUTION,
										S.DOCUMENT_TRANSACTION_ID,
										S.APPROVAL_ID APPROVAL_ID,
										ISNULL(B.SYSTEM_VALUE, '''') DOCUMENT_TYPE,
										S.PROCESS_CODE PROCESS_CODE,
										S.COMPANY_CODE COMPANY_CODE,
										S.SECTION_CODE SECTION_CODE,
										ISNULL(S.EXTERNAL_FLAG, '''') EXTERNAL_FLAG,
										CAST(S.DOCUMENT_DATE as date) DOCUMENT_DATE,
										ISNULL(S.FILE_PATH, '''') FILE_PATH,
										ISNULL(S.DELETE_FLAG, 0) DELETE_FLAG,
										S.DEPARTMENT_ID,
-- 										P.DEPARTMENT_ID AS CREATOR_DEPARTMENT_ID,
										ISNULL(S.DEPARTMENT_CODE, D.DEPARTMENT_CODE) AS DEPARTMENT_CODE,
-- 										UD.DEPARTMENT_CODE AS CREATOR_DEPARTMENT_CODE,
										S.DOCUMENT_CODE DOCUMENT_NO,
										CAST(YEAR(S.DOCUMENT_DATE) as varchar(4)) DOCUMENT_YEAR,
										S.DIVISION DIVISION,
-- 										UD.DIVISION CREATOR_DIVISION,
										ISNULL(S.DIVISION_NAME, DSYS.DIVISION_NAME) AS DIVISION_NAME,
-- 										UDSYS.SYSTEM_VALUE AS CREATOR_DIVISION_NAME,
										S.LOCATION LOCATION,
										'''' IS_APPROVED,
										S.REMARKS REMARKS,
										S.OPERATION_TYPE,
										OSYS.SYSTEM_VALUE AS OPERATION_TYPE_VAL,
										'''' ACTION,
										(SELECT TOP 1 1 FROM TB_R_DOCUMENT_LOG WHERE DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID AND LOG_TYPE = ''4'') as PUBLISH_FLAG,
										DOC.NEXT_REVIEW_DATE,
										MDOC.DOCUMENT_CODE AS CATEGORY_CODE,
										MDOC.DOCUMENT_NAME AS CATEGORY_NAME,
										DOC.STATUS AS DOC_STATUS,
										ISNULL(DOCSTAT.SYSTEM_VALUE, '''') AS DOC_STATUS_VAL,
										ISNULL(OWNERUSER.FULL_NAME, DOC.DOCUMENT_CREATOR) AS OWNER_FULL_NAME,
										-- ACK_TOTAL/ACK_DONE dihitung dari TB_R_DOCUMENT_DISTRIBUTION (target
										-- department distribusi resmi), BUKAN dari jumlah baris TB_R_CTRL_DOCUMENT
										-- lagi - baris CTRL_DOCUMENT bisa nambah tiap ada user klik "Request
										-- Document" (OPERATION_TYPE=2), jadi kalau dipakai sebagai penyebut,
										-- rasio acknowledge jadi salah/menyesatkan (request user 2026-08-11).
										(SELECT COUNT(*) FROM TB_R_DOCUMENT_DISTRIBUTION DD WHERE DD.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID AND DD.STATUS = 1) AS ACK_TOTAL,
										(SELECT COUNT(*) FROM TB_R_DOCUMENT_DISTRIBUTION DD WHERE DD.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID AND DD.STATUS = 1
											AND EXISTS (
												SELECT 1 FROM TB_R_PUBLISH_HISTORY PH
												JOIN TB_R_CTRL_DOCUMENT CT ON CT.DOCUMENT_CTRL_ID = PH.DOCUMENT_CTRL_ID
												WHERE CT.DOCUMENT_TRANSACTION_ID = DD.DOCUMENT_TRANSACTION_ID
												AND PH.DEPARTMENT_ID = DD.DEPARTMENT_ID
											)
										) AS ACK_DONE,
										-- Jumlah divisi unik di antara department tujuan distribusi (ACK_TOTAL
										-- sudah = jumlah department) - request Hendra 2026-08-14: user perlu
										-- lihat berapa divisi/department yang dipilih untuk dokumen ini.
										(SELECT COUNT(DISTINCT DEP.DIVISION) FROM TB_R_DOCUMENT_DISTRIBUTION DD
											JOIN TB_M_DEPARTMENT DEP ON DEP.DEPARTMENT_ID = DD.DEPARTMENT_ID
											WHERE DD.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID AND DD.STATUS = 1
										) AS DIVISION_COUNT,
										-- Target distribusi yang SUDAH ditambahkan di popup Distribution tapi
										-- BELUM di-Send (STATUS=0) - beda dari "belum ada target sama sekali".
										-- Tanpa ini user harus buka popup satu-satu untuk tahu department mana
										-- yang sudah di-cek tapi kelupaan di-Send (request Hendra 2026-08-14).
										(SELECT COUNT(*) FROM TB_R_DOCUMENT_DISTRIBUTION DD
											WHERE DD.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID AND DD.STATUS = 0
										) AS PENDING_DISTRIBUTION_COUNT
									FROM [dbo].[TB_R_CTRL_DOCUMENT] S
									JOIN TB_M_SYSTEM A
										ON A.SYSTEM_TYPE = ''DOC_CTRL_STATUS''
											AND A.SYSTEM_CODE = S.STATUS
									JOIN TB_M_SYSTEM B
										ON B.SYSTEM_TYPE = ''DOCUMENT_TYPE''
											AND B.SYSTEM_CODE = S.DOCUMENT_TYPE
									JOIN TB_M_DEPARTMENT D
										ON D.DEPARTMENT_ID = S.DEPARTMENT_ID
									-- Join by DOCUMENT_TRANSACTION_ID (bukan DOCUMENT_CODE) - satu baris
									-- P4D (S) terikat ke SATU revisi/transaction_id spesifik. Join by
									-- DOCUMENT_CODE saja fan-out kalau ada >1 baris TB_R_DOCUMENT dengan
									-- kode yang sama (kondisi normal sekarang: dokumen current + revisi
									-- draft yang sedang berjalan bisa hidup bersamaan sejak
									-- "Obsolete-control fix" Jul 2026) - tiap baris P4D jadi kelihatan
									-- dobel di grid (bug ditemukan & diperbaiki 2026-08-16).
									JOIN TB_R_DOCUMENT DOC
										ON DOC.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID
									LEFT JOIN TB_M_DOCUMENT MDOC
										ON MDOC.DOCUMENT_ID = DOC.DOCUMENT_ID
									LEFT JOIN TB_M_SYSTEM DOCSTAT
										ON DOCSTAT.SYSTEM_TYPE = ''DOC_STATUS''
											AND DOCSTAT.SYSTEM_CODE = DOC.STATUS
									LEFT JOIN TB_M_USER OWNERUSER
										ON OWNERUSER.USERNAME = DOC.DOCUMENT_CREATOR
									JOIN TB_M_SYSTEM CLSYS
										on CLSYS.SYSTEM_TYPE = ''CLASSIFIED''
											AND CLSYS.SYSTEM_CODE = ISNULL(DOC.CLASSIFIED, ''0'')
									JOIN TB_M_DIVISION DSYS
										on DSYS.DIVISION_CODE = ISNULL(S.DIVISION, ''0'')
									JOIN TB_M_SYSTEM OSYS
										on OSYS.SYSTEM_TYPE = ''OPERATION_TYPE''
											AND OSYS.SYSTEM_CODE = ISNULL(S.OPERATION_TYPE, ''0'')
									JOIN TB_M_USER US
										ON US.USERNAME = S.CREATED_BY
-- 									JOIN (SELECT USERNAME, MAX(POSITION_ID) POSITION_ID, MAX(DIVISION) DIVISION, MAX(DEPARTMENT_ID) DEPARTMENT_ID, MAX(SECTION_ID) SECTION_ID FROM [dbo].[TB_M_USER_POS] GROUP BY USERNAME) 
-- 									P ON US.[USERNAME] = P.[USERNAME]
-- 									JOIN TB_M_DEPARTMENT UD
-- 										ON UD.DEPARTMENT_ID = P.DEPARTMENT_ID
-- 									JOIN TB_M_SYSTEM UDSYS
-- 										on UDSYS.SYSTEM_TYPE = ''DIVISION''
-- 											AND UDSYS.SYSTEM_CODE = ISNULL(UD.DIVISION, ''0'')
									WHERE 1 = 1
									AND ISNULL(S.DELETE_FLAG, 0) = 0'	
									
									IF @DEPARTMENT_ID IS NOT NULL
									BEGIN
										SET @QUERY += ' AND S.DEPARTMENT_ID LIKE ''' + REPLACE(@DEPARTMENT_ID , '*', '%') + ''' '
									END
									
									IF @DIVISION IS NOT NULL
									BEGIN
										SET @QUERY += ' AND S.DIVISION LIKE ''' + REPLACE(@DIVISION , '*', '%') + ''' '
										--SET @QUERY += ' '
									END

									IF @DOCUMENT_CTRL_ID IS NOT NULL
									BEGIN
										SET @QUERY += ' AND S.DOCUMENT_CTRL_ID LIKE ''' + REPLACE(@DOCUMENT_CTRL_ID , '*', '%') + ''' '
									END
									
									IF @DOCUMENT_CODE IS NOT NULL
									BEGIN
										SET @QUERY += ' AND S.DOCUMENT_CODE LIKE ''' + REPLACE(@DOCUMENT_CODE , '*', '%') + ''' '
									END
									
									IF @DOCUMENT_NAME IS NOT NULL
									BEGIN
										SET @QUERY += ' AND S.DOCUMENT_NAME LIKE ''' + REPLACE(@DOCUMENT_NAME , '*', '%') + ''' '
									END
									
									IF @YEAR IS NOT NULL
										BEGIN
										SET @QUERY += ' AND YEAR(S.DOCUMENT_DATE) = ''' + REPLACE(@YEAR , '*', '') + ''' '
									END
									
									IF @OPERATION_TYPE IS NOT NULL
										BEGIN
										SET @QUERY += ' AND S.OPERATION_TYPE = ''' + REPLACE(@OPERATION_TYPE , '*', '') + ''' '
									END
									
									IF @DOCUMENT_TRANSACTION_ID IS NOT NULL
										BEGIN
										SET @QUERY += ' AND S.DOCUMENT_TRANSACTION_ID = ''' + REPLACE(@DOCUMENT_TRANSACTION_ID , '*', '') + ''' '
									END
									
									IF @STATUS IS NOT NULL
										BEGIN
											SET @STATUS = REPLACE(@STATUS, ' ', '');  -- Remove any spaces
											SET @STATUS = '''' + REPLACE(@STATUS, ',', ''',''') + '''';  -- Convert commas to "','"
											
											SET @QUERY += ' AND S.STATUS IN (' + @STATUS + ')';
									END

									IF @DOCUMENT_STATUS IS NOT NULL
										BEGIN
										SET @QUERY += ' AND DOC.STATUS = ''' + @DOCUMENT_STATUS + ''' '
									END

									IF @USERNAME IS NOT NULL AND @DIVISION_IAD_COUNT = 0
										BEGIN										
										SELECT @DIVISION_COUNT = COUNT(DIVISION) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;
										
										IF @DIVISION_COUNT > 0
										BEGIN
											SET @QUERY += ' AND S.DIVISION IN (SELECT DIVISION FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''') '
										END
									END
									
									IF @USERNAME IS NOT NULL AND @DIVISION_IAD_COUNT = 0
										BEGIN
										SELECT @DEPARTMENT_COUNT = COUNT(DEPARTMENT_ID) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;
										
										IF @DEPARTMENT_COUNT > 0
										BEGIN
											SET @QUERY += ' AND S.DEPARTMENT_ID IN (SELECT DEPARTMENT_ID FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''') '
										END
									END

	SET @QUERY += ' 									
								)
								SELECT * FROM data
								WHERE 1 = 1 '
	
	IF (@PageSize IS NOT NULL AND @PageSize > 0) AND @PageNumber IS NOT NULL 
	BEGIN
		SET @QUERY += ' AND RowNumber > '+ CAST((@PageSize * (@PageNumber - 1)) AS VARCHAR) +' AND RowNumber <= ' +CAST(@PageSize + (@PageSize * (@PageNumber - 1)) AS VARCHAR);
	END
	EXEC(@QUERY)
	
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- =====================================================================
-- Position Master saat ini cuma bisa dibaca (sp_PositionMaster_Search /
-- sp_PositionMaster_GetByKey ada, tapi tidak ada Insert/Update/Delete)
-- dan tidak punya halaman admin sama sekali - beda dengan Department,
-- Section, dan Division yang masing-masing punya Controller + View CRUD
-- lengkap. Data TB_M_POSITION (Staff, Section Head, Dept. Head, dst)
-- selama ini hanya bisa diubah langsung lewat database.
--
-- Fix: tambah 3 stored procedure (Insert/Update/Delete) mengikuti pola
-- sp_SectionMaster_* / sp_DivisionMaster_* (validasi wajib isi, cek
-- duplikat, soft delete via DELETE_FLAG), plus daftarkan menu "Position
-- Master" di bawah "Master Data" (M00002) dan Function POSITIONMASTER-
-- ADD/EDIT/DELETE, di-grant ke role Admin (DMS-ADMIN) dulu supaya bisa
-- langsung dites lalu di-share ke role lain lewat halaman Role
-- Authorization.
--
-- Duplikat hanya dicek berdasarkan POSITION_NAME. POSITION_LEVEL SENGAJA
-- BOLEH berulang di beberapa nama posisi - TB_M_WORKFLOW_DOC_H memetakan
-- rute approval berdasarkan CREATOR_LEVEL (angka), bukan nama/ID posisi,
-- jadi ini memang dipakai untuk kasus "grade sama, sebutan beda" (mis.
-- grade 6 = Supervisor di satu bagian, Specialist di bagian lain; atau
-- Dept. Head yang di beberapa departemen disebut Coordinator) - keduanya
-- otomatis ikut alur approval yang sama selama POSITION_LEVEL-nya sama.
-- POSITION_ID == 5 tetap di-hardcode sebagai Executive Officer di kode
-- C#, jadi khusus ID itu jangan diubah/dihapus.
--
-- Catatan: menu di sidebar dan Function (tombol Add/Edit/dst) diatur
-- oleh DUA tabel otorisasi terpisah - TB_M_AUTH_MENU (menu apa yang
-- tampil di sidebar per role) dan TB_M_AUTH_FUNCTION (tombol apa yang
-- aktif per role). Menu baru harus di-grant ke KEDUANYA.
--
-- Idempotent - aman dijalankan ulang.
-- Jalankan di database DMS_NEW
-- =====================================================================

CREATE OR ALTER PROCEDURE [dbo].[sp_PositionMaster_Insert]
	@POSITION_NAME 			VARCHAR(255),
	@POSITION_LEVEL 		INT,
	@LOGIN_USER 				VARCHAR(255),
	@RETURN_MSG 				VARCHAR(MAX) OUTPUT,
	@APPROVER_SCOPE			VARCHAR(20) = NULL  -- 2026-11-06: SECTION/DEPARTMENT/DIVISION/COMPANY, lihat SQL/WorkflowPerCategory_Migration.sql
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT,
					@LOCATION VARCHAR(255) = 'sp_PositionMaster_Insert';

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Position Master', 'Insert', @LOCATION, @LOGIN_USER

	IF @POSITION_NAME IS NULL OR LEN(@POSITION_NAME) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Position Name should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @POSITION_LEVEL IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Position Level should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF ISNULL(@APPROVER_SCOPE, '') NOT IN ('SECTION', 'DEPARTMENT', 'DIVISION', 'COMPANY')
	BEGIN
		SET @RETURN_MSG = 'ERROR: Approver Scope should be Section, Department, Division or Company';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF EXISTS (SELECT TOP 1 1 FROM [dbo].[TB_M_POSITION]
	WHERE [POSITION_NAME] = @POSITION_NAME
	AND ISNULL([DELETE_FLAG], 0) != 1)
	BEGIN
		SET @RETURN_MSG = 'ERROR: Data already exist Position Name = ' + @POSITION_NAME;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	INSERT INTO [dbo].[TB_M_POSITION] (
		POSITION_NAME,
		POSITION_LEVEL,
		APPROVER_SCOPE,
		DELETE_FLAG,
		CREATED_DT,
		CREATED_BY,
		CHANGED_DT,
		CHANGED_BY
	) VALUES (
		@POSITION_NAME,
		@POSITION_LEVEL,
		@APPROVER_SCOPE,
		0,
		GETDATE(),
		@LOGIN_USER,
		GETDATE(),
		@LOGIN_USER
	)

	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_PositionMaster_Update]
	@POSITION_ID				INT,
	@POSITION_NAME 			VARCHAR(255),
	@POSITION_LEVEL 		INT,
	@LOGIN_USER 				VARCHAR(255),
	@RETURN_MSG 				VARCHAR(MAX) OUTPUT,
	@APPROVER_SCOPE			VARCHAR(20) = NULL  -- 2026-11-06: SECTION/DEPARTMENT/DIVISION/COMPANY, lihat SQL/WorkflowPerCategory_Migration.sql
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT,
					@LOCATION VARCHAR(255) = 'sp_PositionMaster_Update';

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Position Master', 'Update', @LOCATION, @LOGIN_USER

	IF @POSITION_NAME IS NULL OR LEN(@POSITION_NAME) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Position Name should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @POSITION_LEVEL IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Position Level should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	-- NULL = pemanggil lama tanpa field ini: cakupan tidak diubah
	IF @APPROVER_SCOPE IS NOT NULL AND @APPROVER_SCOPE NOT IN ('SECTION', 'DEPARTMENT', 'DIVISION', 'COMPANY')
	BEGIN
		SET @RETURN_MSG = 'ERROR: Approver Scope should be Section, Department, Division or Company';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF EXISTS (SELECT TOP 1 1 FROM [dbo].[TB_M_POSITION]
	WHERE [POSITION_NAME] = @POSITION_NAME
	AND [POSITION_ID] != @POSITION_ID
	AND ISNULL([DELETE_FLAG], 0) != 1)
	BEGIN
		SET @RETURN_MSG = 'ERROR: Data already exist Position Name = ' + @POSITION_NAME;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	UPDATE [dbo].[TB_M_POSITION]
	SET POSITION_NAME 	= @POSITION_NAME,
			POSITION_LEVEL = @POSITION_LEVEL,
			APPROVER_SCOPE = ISNULL(@APPROVER_SCOPE, APPROVER_SCOPE),
			CHANGED_DT			= GETDATE(),
			CHANGED_BY 			= @LOGIN_USER
	WHERE POSITION_ID = @POSITION_ID

	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- Saves a user's position. Which organisation fields a position needs follows its
-- APPROVER_SCOPE in Position Master (2026-11-17; before, only position ids 1-7 were
-- known and any other position, e.g. Supervisor, was silently not saved):
--   COMPANY    no division / department / section (Direktur, Presiden Direktur)
--   DIVISION   division                            (Div. Head, Executive Officer)
--   DEPARTMENT division + department                (Dept. Head, Specialist)
--   SECTION    division + department + section      (Staff, Section Head, Supervisor, ...)
-- Head positions (2-7) have one holder per organisation unit. A user has one position;
-- Executive Officer (5) may hold several divisions (the controller deletes first, then
-- calls this once per division).
CREATE OR ALTER PROCEDURE [dbo].[sp_UserPosition_InsertUpdate]
	@USERNAME 			VARCHAR(255),
	@POSITION_ID		INT,
	@DIVISION				VARCHAR(255),
	@DEPARTMENT_ID	INT,
	@SECTION_ID			INT,
	@LOGIN_USER 		VARCHAR(255),
	@RETURN_MSG 		VARCHAR(MAX) OUTPUT
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT,
					@LOCATION VARCHAR(255) = 'sp_UserPosition_InsertUpdate';

	DECLARE @positionName VARCHAR(255), @scope VARCHAR(20), @deptCode VARCHAR(255), @sectionName VARCHAR(255);

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'User Position', 'Insert Update', @LOCATION, @LOGIN_USER

	IF @POSITION_ID IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Position should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	SELECT @positionName = POSITION_NAME,
	       @scope = UPPER(ISNULL(NULLIF(LTRIM(RTRIM(APPROVER_SCOPE)), ''), 'SECTION'))
	FROM [dbo].[TB_M_POSITION]
	WHERE POSITION_ID = @POSITION_ID AND ISNULL(DELETE_FLAG, 0) = 0;

	IF @positionName IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Position not found or inactive';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	-- Keep only the fields the scope uses.
	IF @scope = 'COMPANY'    SELECT @DIVISION = NULL, @DEPARTMENT_ID = NULL, @SECTION_ID = NULL;
	IF @scope = 'DIVISION'   SELECT @DEPARTMENT_ID = NULL, @SECTION_ID = NULL;
	IF @scope = 'DEPARTMENT' SET @SECTION_ID = NULL;
	IF LEN(ISNULL(@DIVISION, '')) < 1 SET @DIVISION = NULL;

	IF @scope IN ('DIVISION', 'DEPARTMENT', 'SECTION') AND @DIVISION IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Division should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @scope IN ('DEPARTMENT', 'SECTION') AND @DEPARTMENT_ID IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Department should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @scope = 'SECTION' AND @SECTION_ID IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Section should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	-- Head positions: one holder per organisation unit.
	IF @POSITION_ID IN (2, 3, 4, 5, 6, 7)
	   AND EXISTS (	SELECT TOP 1 1 FROM [dbo].[TB_M_USER_POS]
					WHERE POSITION_ID = @POSITION_ID
					AND ISNULL(DIVISION, '') = ISNULL(@DIVISION, '')
					AND ISNULL(DEPARTMENT_ID, 0) = ISNULL(@DEPARTMENT_ID, 0)
					AND ISNULL(SECTION_ID, 0) = ISNULL(@SECTION_ID, 0)
					AND USERNAME != @USERNAME)
	BEGIN
		SELECT @deptCode = DEPARTMENT_CODE FROM TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @DEPARTMENT_ID
		SELECT @sectionName = SECTION_NAME FROM TB_M_SECTION WHERE SECTION_ID = @SECTION_ID

		SET @RETURN_MSG = 'ERROR : Position ' + @positionName
			+ ISNULL(' in Division ' + @DIVISION, '')
			+ ISNULL(', Department ' + @deptCode, '')
			+ ISNULL(' and Section ' + @sectionName, '')
			+ ' is Already Exists';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @POSITION_ID = 5
	BEGIN
		IF NOT EXISTS (	SELECT TOP 1 1 FROM [dbo].[TB_M_USER_POS]
						WHERE POSITION_ID = @POSITION_ID AND DIVISION = @DIVISION AND USERNAME = @USERNAME)
		BEGIN
			INSERT INTO [dbo].[TB_M_USER_POS] (USERNAME, POSITION_ID, DIVISION)
			VALUES (@USERNAME, @POSITION_ID, @DIVISION)
		END
	END
	ELSE
	BEGIN
		DELETE FROM [dbo].[TB_M_USER_POS] WHERE USERNAME = @USERNAME;

		INSERT INTO [dbo].[TB_M_USER_POS] (USERNAME, POSITION_ID, DIVISION, DEPARTMENT_ID, SECTION_ID)
		VALUES (@USERNAME, @POSITION_ID, @DIVISION, @DEPARTMENT_ID, @SECTION_ID)
	END

	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- 2026-11-06: ikut kembalikan DOCUMENT_ID (alur khusus kategori) dan
-- IS_MANDATORY (langkah wajib) - wajib lengkap karena dibaca lewat
-- FromSqlRaw<WorkflowDoc>.
CREATE OR ALTER PROCEDURE [dbo].[sp_Workflow_DocGetByCode]
	@WORKFLOW_DOC_ID  	int,
	@DOCUMENT_LEVEL     int
AS
BEGIN
	SET NOCOUNT ON;

	SELECT
		CAST(W.WORKFLOW_DOC_ID AS INT) AS WORKFLOW_DOC_ID,
		H.DOCUMENT_LEVEL,
		H.CREATOR_LEVEL,
		H.DOCUMENT_ID,
		H.IS_ACTIVE,
		CAST(W.WORKFLOW_SEQ AS INT) AS WORKFLOW_SEQ,
		W.POSITION_ID,
		U.POSITION_NAME,
		W.LABEL,
		W.IS_MANDATORY,
		W.CREATED_DT,
		W.CREATED_BY,
		W.CHANGED_DT,
		W.CHANGED_BY
	FROM [dbo].[TB_M_WORKFLOW_DOC_D] W
	JOIN [dbo].[TB_M_WORKFLOW_DOC_H] H ON H.WORKFLOW_DOC_ID = W.WORKFLOW_DOC_ID
	JOIN [dbo].[TB_M_POSITION] U ON W.POSITION_ID = U.POSITION_ID
	WHERE (@WORKFLOW_DOC_ID IS NULL OR H.WORKFLOW_DOC_ID = @WORKFLOW_DOC_ID)
	AND (@DOCUMENT_LEVEL IS NULL OR H.DOCUMENT_LEVEL = @DOCUMENT_LEVEL)
	ORDER BY W.WORKFLOW_SEQ ASC;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- 2026-11-06: kolom disamakan dengan sp_Workflow_DocGetByCode (DOCUMENT_ID,
-- IS_MANDATORY) - dibaca lewat FromSqlRaw<WorkflowDoc>.
CREATE OR ALTER PROCEDURE [dbo].[sp_Workflow_DocGetByName]
	@DOCUMENT_LEVEL  	INT
AS
BEGIN
	SET NOCOUNT ON;

	SELECT
		CAST(W.WORKFLOW_DOC_ID AS INT) AS WORKFLOW_DOC_ID,
		H.DOCUMENT_LEVEL,
		H.CREATOR_LEVEL,
		H.DOCUMENT_ID,
		H.IS_ACTIVE,
		CAST(W.WORKFLOW_SEQ AS INT) AS WORKFLOW_SEQ,
		W.POSITION_ID,
		U.POSITION_NAME AS POSITION_NAME,
		W.LABEL,
		W.IS_MANDATORY,
		W.CREATED_DT,
		W.CREATED_BY,
		W.CHANGED_DT,
		W.CHANGED_BY
	FROM [dbo].[TB_M_WORKFLOW_DOC_D] W
	JOIN [dbo].[TB_M_WORKFLOW_DOC_H] H ON H.WORKFLOW_DOC_ID = W.WORKFLOW_DOC_ID
	JOIN [dbo].[TB_M_POSITION] U ON W.POSITION_ID = U.POSITION_ID
	WHERE (@DOCUMENT_LEVEL IS NULL OR H.DOCUMENT_LEVEL = @DOCUMENT_LEVEL)
	ORDER BY W.WORKFLOW_SEQ ASC;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- Bahan peringatan dampak sebelum alur diubah, dinonaktifkan, diaktifkan, atau
-- dihapus (Approval Workflow Setup). Request Hendra 2026-11-07.
--
-- IN_PROGRESS_DOCS / REJECTED_DOCS adalah dokumen yang saat ini memakai alur ini:
-- level dan kategorinya cocok, dan level jabatan pembuatnya sama. TB_R_APPROVAL_H
-- belum mencatat WORKFLOW_DOC_ID, jadi angkanya perkiraan dari data sekarang.
CREATE OR ALTER PROCEDURE [dbo].[sp_Workflow_DocImpact]
	@WORKFLOW_DOC_ID INT
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @DOCUMENT_LEVEL INT, @CREATOR_LEVEL INT, @DOCUMENT_ID INT, @IS_ACTIVE BIT;

	SELECT @DOCUMENT_LEVEL = DOCUMENT_LEVEL, @CREATOR_LEVEL = CREATOR_LEVEL, @DOCUMENT_ID = DOCUMENT_ID, @IS_ACTIVE = IS_ACTIVE
	FROM dbo.TB_M_WORKFLOW_DOC_H
	WHERE WORKFLOW_DOC_ID = @WORKFLOW_DOC_ID;

	IF @DOCUMENT_LEVEL IS NULL RETURN;

	;WITH DOCS AS (
		SELECT D.STATUS
		FROM dbo.TB_R_DOCUMENT D
		CROSS APPLY dbo.fn_WorkflowDoc_Creator(D.DOCUMENT_CREATOR) C
		WHERE ISNULL(D.DELETE_FLAG, 0) = 0
		AND D.APPROVAL_ID IS NOT NULL
		AND TRY_CONVERT(INT, D.LEVEL_CODE) = @DOCUMENT_LEVEL
		AND C.POSITION_LEVEL = @CREATOR_LEVEL
		AND (
			(@DOCUMENT_ID IS NOT NULL AND TRY_CONVERT(INT, D.DOCUMENT_ID) = @DOCUMENT_ID)
			OR (@DOCUMENT_ID IS NULL AND NOT EXISTS (
				SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_H O
				WHERE O.IS_ACTIVE = 1 AND O.CREATOR_LEVEL = @CREATOR_LEVEL
				AND O.DOCUMENT_ID = TRY_CONVERT(INT, D.DOCUMENT_ID)))
		)
	)
	SELECT
		@IS_ACTIVE AS IS_ACTIVE,
		@DOCUMENT_LEVEL AS DOCUMENT_LEVEL,
		@CREATOR_LEVEL AS CREATOR_LEVEL,
		@DOCUMENT_ID AS DOCUMENT_ID,
		(SELECT DOCUMENT_CODE FROM dbo.TB_M_DOCUMENT WHERE DOCUMENT_ID = @DOCUMENT_ID) AS DOCUMENT_CODE,
		-- Alur kategori: masih ada alur default aktif sebagai cadangan?
		CAST(CASE WHEN EXISTS (
			SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_H O
			WHERE O.IS_ACTIVE = 1 AND O.DOCUMENT_ID IS NULL
			AND O.DOCUMENT_LEVEL = @DOCUMENT_LEVEL AND O.CREATOR_LEVEL = @CREATOR_LEVEL
			AND O.WORKFLOW_DOC_ID <> @WORKFLOW_DOC_ID
		) THEN 1 ELSE 0 END AS BIT) AS HAS_DEFAULT_WORKFLOW,
		-- Alur default: kategori di level ini yang bergantung padanya.
		CASE WHEN @DOCUMENT_ID IS NULL THEN STUFF((
			SELECT ', ' + M.DOCUMENT_CODE
			FROM dbo.TB_M_DOCUMENT M
			WHERE M.[LEVEL] = @DOCUMENT_LEVEL AND ISNULL(M.DELETE_FLAG, 0) = 0
			AND NOT EXISTS (
				SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_H O
				WHERE O.IS_ACTIVE = 1 AND O.CREATOR_LEVEL = @CREATOR_LEVEL AND O.DOCUMENT_ID = M.DOCUMENT_ID)
			ORDER BY M.DOCUMENT_CODE
			FOR XML PATH(''), TYPE).value('.', 'VARCHAR(MAX)'), 1, 2, '') END AS DEPENDENT_CATEGORIES,
		(SELECT COUNT(*)
			FROM dbo.TB_M_USER U
			CROSS APPLY dbo.fn_WorkflowDoc_Creator(U.USERNAME) C
			WHERE ISNULL(U.DELETE_FLAG, 0) = 0 AND C.POSITION_LEVEL = @CREATOR_LEVEL) AS CREATOR_USERS,
		(SELECT COUNT(*) FROM DOCS WHERE STATUS = '0') AS IN_PROGRESS_DOCS,
		(SELECT COUNT(*) FROM DOCS WHERE STATUS = '2') AS REJECTED_DOCS;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- LABEL diisi nama jabatan (lihat SQL/Fix_WorkflowDocInsertDetail_Label.sql -
-- file ini dulu belum ikut ter-update).
-- 2026-11-06: @IS_MANDATORY (opsional, default 0) - langkah wajib, lihat
-- sp_WorkflowDoc_Create. @LABEL (opsional): label langkah ("Dibuat Oleh", dst.)
-- dipertahankan saat alur disimpan ulang lewat menu; kosong = nama jabatan.
CREATE OR ALTER PROCEDURE [dbo].[sp_Workflow_DocInsertDetail]
	@WORKFLOW_DOC_ID		INT,
	@WORKFLOW_SEQ 			INT,
	@POSITION_ID 			  INT,
	@LOGIN_USER 				VARCHAR(255),
	@RETURN_MSG 				VARCHAR(MAX) OUTPUT,
	@IS_MANDATORY				BIT = 0,
	@LABEL							VARCHAR(255) = NULL
AS
BEGIN TRY

	DECLARE @PROCESS_ID BIGINT,
					@LOCATION VARCHAR(255) = 'sp_Workflow_DocInsertDetail';

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Workflow Document Detail', 'Insert', @LOCATION, @LOGIN_USER

	IF @WORKFLOW_DOC_ID IS NULL OR LEN(@WORKFLOW_DOC_ID) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Workflow Doc ID should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @WORKFLOW_SEQ IS NULL OR LEN(@WORKFLOW_SEQ) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Sequence should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @POSITION_ID IS NULL OR LEN(@POSITION_ID) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Position Id should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	INSERT INTO [dbo].[TB_M_WORKFLOW_DOC_D] (
		WORKFLOW_DOC_ID,
		WORKFLOW_SEQ,
		POSITION_ID,
		LABEL,
		IS_MANDATORY,
		CREATED_DT,
		CREATED_BY,
		CHANGED_DT,
		CHANGED_BY
	) VALUES (
		@WORKFLOW_DOC_ID,
		@WORKFLOW_SEQ,
		@POSITION_ID,
		-- default label: the position name
		ISNULL(NULLIF(LTRIM(RTRIM(@LABEL)), ''), (SELECT POSITION_NAME FROM TB_M_POSITION WHERE POSITION_ID = @POSITION_ID)),
		ISNULL(@IS_MANDATORY, 0),
		GETDATE(),
		@LOGIN_USER,
		GETDATE(),
		@LOGIN_USER
	)

	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 1;

END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- 2026-11-06 (workflow per Document Category, request Hendra):
--  * DOCUMENT_ID / DOCUMENT_CODE: kosong = alur default level, terisi = alur
--    khusus kategori itu.
--  * CREATOR_NAME = semua jabatan dengan POSITION_LEVEL = CREATOR_LEVEL
--    (dulu di-join ke POSITION_ID, salah untuk jabatan yang ID-nya beda dari
--    levelnya, mis. Supervisor ID 9 level 2).
--  * Approver chain menandai langkah wajib dengan "*".
--  * NOTES: peringatan kombinasi - alur kategori yang tidak mencakup level
--    pembuat yang ada di alur default levelnya (pembuat level itu diam-diam
--    memakai alur default).
-- 2026-11-07: IS_ACTIVE; NOTES hanya menghitung alur aktif.
CREATE OR ALTER PROCEDURE [dbo].[sp_Workflow_DocSearch]
	@CREATOR_LEVEL  	int,
	@DOCUMENT_LEVEL  	int,
	@PageNumber 			int,
	@PageSize 				int
AS
BEGIN
	SET NOCOUNT ON;

	;WITH data AS (
		SELECT
			ROW_NUMBER() OVER (ORDER BY W.DOCUMENT_LEVEL ASC, CASE WHEN W.DOCUMENT_ID IS NULL THEN 0 ELSE 1 END, M.DOCUMENT_CODE, W.CREATOR_LEVEL, W.IS_ACTIVE DESC, W.WORKFLOW_DOC_ID DESC) AS RowNumber,
			W.WORKFLOW_DOC_ID,
			W.DOCUMENT_LEVEL,
			W.CREATOR_LEVEL,
			W.DOCUMENT_ID,
			W.IS_ACTIVE,
			M.DOCUMENT_CODE,
			CAST(ISNULL(STUFF((
				SELECT ', ' + P.POSITION_NAME
				FROM dbo.TB_M_POSITION P
				WHERE P.POSITION_LEVEL = W.CREATOR_LEVEL AND ISNULL(P.DELETE_FLAG, 0) = 0
				ORDER BY P.POSITION_ID
				FOR XML PATH(''), TYPE).value('.', 'NVARCHAR(MAX)'), 1, 2, ''), 'Level ' + CAST(W.CREATOR_LEVEL AS VARCHAR)) AS VARCHAR(MAX)) AS CREATOR_NAME,
			CAST((SELECT MAX(WORKFLOW_SEQ) FROM dbo.TB_M_WORKFLOW_DOC_D WHERE WORKFLOW_DOC_ID = W.WORKFLOW_DOC_ID) AS INT) AS WORKFLOW_SEQ,
			CAST(STUFF((
				SELECT ', ' + CONVERT(NVARCHAR(50), DD.POSITION_ID)
				FROM dbo.TB_M_WORKFLOW_DOC_D DD
				WHERE DD.WORKFLOW_DOC_ID = W.WORKFLOW_DOC_ID
				ORDER BY DD.WORKFLOW_SEQ
				FOR XML PATH(''), TYPE).value('.', 'NVARCHAR(MAX)'), 1, 2, '') AS VARCHAR(MAX)) AS POSITION_ID_ARR,
			CAST(STUFF((
				SELECT ', ' + ISNULL(P.POSITION_NAME, '?') + CASE WHEN DD.IS_MANDATORY = 1 THEN ' *' ELSE '' END
				FROM dbo.TB_M_WORKFLOW_DOC_D DD
				LEFT JOIN dbo.TB_M_POSITION P ON P.POSITION_ID = DD.POSITION_ID
				WHERE DD.WORKFLOW_DOC_ID = W.WORKFLOW_DOC_ID
				ORDER BY DD.WORKFLOW_SEQ
				FOR XML PATH(''), TYPE).value('.', 'NVARCHAR(MAX)'), 1, 2, '') AS VARCHAR(MAX)) AS POSITION_NAME,
			CAST(CASE
				WHEN W.DOCUMENT_ID IS NOT NULL AND W.IS_ACTIVE = 1 THEN
					CASE WHEN EXISTS (
						SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_H D
						WHERE D.IS_ACTIVE = 1 AND D.DOCUMENT_ID IS NULL AND D.DOCUMENT_LEVEL = W.DOCUMENT_LEVEL
						AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_H C WHERE C.IS_ACTIVE = 1 AND C.DOCUMENT_ID = W.DOCUMENT_ID AND C.CREATOR_LEVEL = D.CREATOR_LEVEL))
					THEN 'Creator level ' + STUFF((
						SELECT ', ' + CAST(D.CREATOR_LEVEL AS VARCHAR)
						FROM dbo.TB_M_WORKFLOW_DOC_H D
						WHERE D.IS_ACTIVE = 1 AND D.DOCUMENT_ID IS NULL AND D.DOCUMENT_LEVEL = W.DOCUMENT_LEVEL
						AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_H C WHERE C.IS_ACTIVE = 1 AND C.DOCUMENT_ID = W.DOCUMENT_ID AND C.CREATOR_LEVEL = D.CREATOR_LEVEL)
						ORDER BY D.CREATOR_LEVEL
						FOR XML PATH(''), TYPE).value('.', 'VARCHAR(MAX)'), 1, 2, '')
						+ ' not set for ' + ISNULL(M.DOCUMENT_CODE, '?')
						+ ' - those creators use the default level workflow'
					END
			END AS VARCHAR(MAX)) AS NOTES,
			W.CREATED_DT,
			W.CREATED_BY,
			W.CHANGED_DT,
			W.CHANGED_BY
		FROM dbo.TB_M_WORKFLOW_DOC_H W
		LEFT JOIN dbo.TB_M_DOCUMENT M ON M.DOCUMENT_ID = W.DOCUMENT_ID
		WHERE (@CREATOR_LEVEL IS NULL OR W.CREATOR_LEVEL = @CREATOR_LEVEL)
		AND (@DOCUMENT_LEVEL IS NULL OR W.DOCUMENT_LEVEL = @DOCUMENT_LEVEL)
	)
	SELECT * FROM data
	WHERE (@PageSize IS NULL OR @PageNumber IS NULL)
	   OR (RowNumber > @PageSize * (@PageNumber - 1) AND RowNumber <= @PageSize * @PageNumber)
	ORDER BY RowNumber;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- Membuat approval chain (TB_R_APPROVAL_H/D) untuk satu dokumen.
--
-- 2026-11-06 (request Hendra, lihat SQL/WorkflowPerCategory_Migration.sql):
--  * @DOCUMENT_ID (opsional, parameter terakhir supaya pemanggil lama tetap
--    jalan): kalau Document Category punya alur khusus, alur itu yang dipakai;
--    kalau tidak, alur default per DOCUMENT_LEVEL seperti sebelumnya.
--  * Approver dicari sesuai TB_M_POSITION.APPROVER_SCOPE, bukan lagi IF per
--    POSITION_ID yang ditulis di sini.
--  * Langkah IS_MANDATORY = 1 yang approvernya tidak ditemukan membatalkan
--    pembuatan approval (sebelumnya semua langkah kosong dilewati diam-diam).
--    Langkah tidak wajib tetap dilewati seperti dulu.
--  * Pencarian langkah & approver ada di dbo.fn_WorkflowDoc_* - dipakai juga
--    sp_WorkflowDoc_Preview, jadi pratinjau = hasil sebenarnya.
CREATE OR ALTER PROCEDURE [dbo].[sp_WorkflowDoc_Create]
	@DOCUMENT_LEVEL 	INT,
	@LOGIN_USER 			VARCHAR(255),
	@REMARK			 			VARCHAR(MAX),
	@MENU_ID		 			VARCHAR(50),
	@DOCUMENT_CREATOR VARCHAR(50),
	@RETURN_MSG 			VARCHAR(MAX) OUTPUT,
	@RETURN_ID	 			VARCHAR(MAX) OUTPUT,
	@DOCUMENT_ID			INT = NULL
	-- 2026-11-17: organisation of the DOCUMENT (owner department); approvers are searched
	-- there, not in the creator's department. NULL = the creator's (callers before).
	,@DIVISION				VARCHAR(50) = NULL
	,@DEPARTMENT_ID		INT = NULL
	,@SECTION_CODE			VARCHAR(50) = NULL
AS
BEGIN TRY
	SET NOCOUNT ON;
	SET @RETURN_ID = 0;

	DECLARE @SECTION_ID INT = (
		SELECT TOP 1 S.SECTION_ID FROM dbo.TB_M_SECTION S
		JOIN dbo.TB_M_DEPARTMENT DP ON DP.DEPARTMENT_CODE = S.DEPARTMENT_CODE
		WHERE DP.DEPARTMENT_ID = @DEPARTMENT_ID AND S.SECTION_CODE = @SECTION_CODE AND ISNULL(S.DELETE_FLAG, 0) <> 2);

	DECLARE @CREATOR_LEVEL INT,
					@POSITION_NAME VARCHAR(255),
					@WORKFLOW_DOC_ID INT,
					@IS_CATEGORY_WORKFLOW BIT;

	SELECT @CREATOR_LEVEL = POSITION_LEVEL, @POSITION_NAME = POSITION_NAME
	FROM dbo.fn_WorkflowDoc_Creator(@DOCUMENT_CREATOR);

	IF @CREATOR_LEVEL IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: User Position for ' + ISNULL(@DOCUMENT_CREATOR, '(empty)') + ' not found.'
		RETURN 0;
	END

	SELECT @WORKFLOW_DOC_ID = WORKFLOW_DOC_ID, @IS_CATEGORY_WORKFLOW = IS_CATEGORY_WORKFLOW
	FROM dbo.fn_WorkflowDoc_FindHeader(@DOCUMENT_LEVEL, @DOCUMENT_ID, @CREATOR_LEVEL);

	IF @WORKFLOW_DOC_ID IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Workflow for Document level ' + CAST(@DOCUMENT_LEVEL AS VARCHAR) + ' and creator level ' + @POSITION_NAME + ' not found.'
		RETURN 0;
	END

	-- Langkah alur + approver hasil pencarian. ACTUAL_SEQ = nomor urut yang
	-- benar-benar dipakai di TB_R_APPROVAL_D: rapat 1,2,3,... hanya untuk
	-- langkah yang approvernya ada (langkah tidak wajib yang kosong dilewati,
	-- request Hendra 2026-08-18) - kode lain (mis. pemetaan kotak tanda tangan
	-- STEPn di GeneratePengesahanPdf) berasumsi urutan rapat.
	DECLARE @STEPS TABLE (
		WORKFLOW_SEQ INT,
		POSITION_ID INT,
		POSITION_NAME VARCHAR(255),
		LABEL VARCHAR(255),
		IS_MANDATORY BIT,
		APPROVER VARCHAR(50),
		ACTUAL_SEQ INT NULL
	);

	INSERT INTO @STEPS (WORKFLOW_SEQ, POSITION_ID, POSITION_NAME, LABEL, IS_MANDATORY, APPROVER)
	SELECT WORKFLOW_SEQ, POSITION_ID, POSITION_NAME, LABEL, IS_MANDATORY, APPROVER
	FROM dbo.fn_WorkflowDoc_Steps(@WORKFLOW_DOC_ID, @DOCUMENT_CREATOR, @DIVISION, @DEPARTMENT_ID, @SECTION_ID);

	-- Langkah wajib tanpa approver: batalkan SEBELUM apa pun ditulis
	DECLARE @MISSING VARCHAR(MAX);
	SELECT @MISSING = STUFF((
		SELECT ', ' + ISNULL(POSITION_NAME, 'Position ' + CAST(POSITION_ID AS VARCHAR))
		FROM @STEPS
		WHERE IS_MANDATORY = 1 AND APPROVER IS NULL
		ORDER BY WORKFLOW_SEQ
		FOR XML PATH(''), TYPE).value('.', 'VARCHAR(MAX)'), 1, 2, '');

	IF @MISSING IS NOT NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Mandatory approver not found: ' + @MISSING
			+ '. No user holds this position for creator ' + @DOCUMENT_CREATOR
			+ ' - complete the User Position data first.';
		RETURN 0;
	END

	-- Jaring pengaman: kalau SEMUA posisi di chain ternyata kosong (org belum
	-- lengkap sama sekali), jangan buat approval header tanpa satupun approver -
	-- dokumen akan macet permanen di "Waiting Approval".
	IF NOT EXISTS (SELECT 1 FROM @STEPS WHERE APPROVER IS NOT NULL)
	BEGIN
		SET @RETURN_MSG = 'ERROR: No approver found for any step in this workflow (Document level ' + CAST(@DOCUMENT_LEVEL AS VARCHAR) + ', creator level ' + @POSITION_NAME + ') - all positions in the chain are unfilled.';
		RETURN 0;
	END

	;WITH N AS (
		SELECT ACTUAL_SEQ, ROW_NUMBER() OVER (ORDER BY WORKFLOW_SEQ) AS RN
		FROM @STEPS WHERE APPROVER IS NOT NULL
	)
	UPDATE N SET ACTUAL_SEQ = RN;

	-- Insert Approval Header
	DECLARE @APPROVAL_ID INT;

	INSERT INTO [dbo].[TB_R_APPROVAL_H] (
		[APPROVAL_DATE],
		[APPROVAL_STATUS],
		[CURRENT_SEQ],
		[CREATOR],
		[MENU_ID],
		[CREATED_BY],
		[CREATED_DT]
	)
	VALUES (
		GETDATE(),
		0,
		1,
		@LOGIN_USER,
		@MENU_ID,
		@LOGIN_USER,
		GETDATE()
	)

	IF @@ROWCOUNT = 0
	BEGIN
		SET @RETURN_MSG = 'ERROR: Create Workflow for Document level ' + CAST(@DOCUMENT_LEVEL AS VARCHAR) + ' and creator level ' + @POSITION_NAME
		RETURN 0;
	END

	SET @APPROVAL_ID = SCOPE_IDENTITY();

	-- Insert Approval Detail. Langkah pertama yang approvernya = pembuat
	-- langsung dianggap approve (auto-approve pembuat), membawa @REMARK.
	INSERT INTO [dbo].[TB_R_APPROVAL_D] (
		[APPROVAL_ID],
		[WORKFLOW_SEQ],
		[APPROVER],
		[STATUS],
		[REMARK],
		[LABEL],
		[CREATED_BY],
		[CREATED_DT],
		[CHANGED_BY],
		[CHANGED_DT]
	)
	SELECT
		@APPROVAL_ID,
		S.ACTUAL_SEQ,
		S.APPROVER,
		CASE WHEN S.ACTUAL_SEQ = 1 AND S.APPROVER = @DOCUMENT_CREATOR THEN 1 ELSE 0 END,
		CASE WHEN S.ACTUAL_SEQ = 1 AND S.APPROVER = @DOCUMENT_CREATOR THEN @REMARK ELSE NULL END,
		S.LABEL,
		@LOGIN_USER,
		GETDATE(),
		CASE WHEN S.ACTUAL_SEQ = 1 AND S.APPROVER = @DOCUMENT_CREATOR THEN @DOCUMENT_CREATOR ELSE NULL END,
		CASE WHEN S.ACTUAL_SEQ = 1 AND S.APPROVER = @DOCUMENT_CREATOR THEN GETDATE() ELSE NULL END
	FROM @STEPS S
	WHERE S.ACTUAL_SEQ IS NOT NULL
	ORDER BY S.ACTUAL_SEQ;

	-- Update Approval Header: lanjut ke seq pending berikutnya
	IF EXISTS (SELECT 1 FROM @STEPS WHERE ACTUAL_SEQ = 1 AND APPROVER = @DOCUMENT_CREATOR)
	BEGIN
		DECLARE @NEXT_SEQ INT;
		SELECT @NEXT_SEQ = MIN(WORKFLOW_SEQ)
		FROM [dbo].[TB_R_APPROVAL_D]
		WHERE APPROVAL_ID = @APPROVAL_ID AND [STATUS] = 0;

		UPDATE [dbo].[TB_R_APPROVAL_H]
		SET [CURRENT_SEQ] = ISNULL(@NEXT_SEQ, [CURRENT_SEQ] + 1),
				[CHANGED_BY] = @LOGIN_USER,
				[CHANGED_DT] = GETDATE()
		WHERE APPROVAL_ID = @APPROVAL_ID
	END

	SET @RETURN_ID = @APPROVAL_ID;
	SET @RETURN_MSG = 'Successfully Create Workflow for Document level ' + CAST(@DOCUMENT_LEVEL AS VARCHAR) + ' and creator level ' + @POSITION_NAME
		+ CASE WHEN @IS_CATEGORY_WORKFLOW = 1 THEN ' (category workflow)' ELSE '' END;
	RETURN 1;

END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	RETURN 0;
END CATCH
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
-- Pratinjau approval chain sebelum dokumen disimpan (Document Preparation).
-- Memakai fungsi yang sama dengan sp_WorkflowDoc_Create, jadi hasilnya sama
-- persis dengan chain yang nanti benar-benar dibuat (request Hendra 2026-11-06).
--
-- Satu baris per langkah alur. STATUS:
--   OK          - approver ditemukan (APPROVER terisi)
--   AUTO        - langkah pertama yang approvernya pembuat sendiri (langsung approve)
--   SKIP        - tidak ada user di cakupan jabatan itu, langkah tidak wajib -> dilewati
--   MISSING     - sama, tetapi langkah WAJIB -> dokumen tidak bisa disimpan
--   SAME        - approvernya sudah menandatangani langkah sebelumnya -> digabung (2026-11-17)
-- Kalau pembuat/alur tidak ditemukan: satu baris STATUS = NO_CREATOR / NO_WORKFLOW.
CREATE OR ALTER PROCEDURE [dbo].[sp_WorkflowDoc_Preview]
	@DOCUMENT_LEVEL 	INT,
	@DOCUMENT_ID			INT,
	@DOCUMENT_CREATOR VARCHAR(50),
	-- 2026-11-17: organisation of the document, see sp_WorkflowDoc_Create.
	@DIVISION				VARCHAR(50) = NULL,
	@DEPARTMENT_ID		INT = NULL,
	@SECTION_CODE			VARCHAR(50) = NULL
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @SECTION_ID INT = (
		SELECT TOP 1 S.SECTION_ID FROM dbo.TB_M_SECTION S
		JOIN dbo.TB_M_DEPARTMENT DP ON DP.DEPARTMENT_CODE = S.DEPARTMENT_CODE
		WHERE DP.DEPARTMENT_ID = @DEPARTMENT_ID AND S.SECTION_CODE = @SECTION_CODE AND ISNULL(S.DELETE_FLAG, 0) <> 2);

	DECLARE @CREATOR_LEVEL INT, @CREATOR_POSITION VARCHAR(255),
					@WORKFLOW_DOC_ID INT, @IS_CATEGORY_WORKFLOW BIT;

	SELECT @CREATOR_LEVEL = POSITION_LEVEL, @CREATOR_POSITION = POSITION_NAME
	FROM dbo.fn_WorkflowDoc_Creator(@DOCUMENT_CREATOR);

	IF @CREATOR_LEVEL IS NULL
	BEGIN
		SELECT 'NO_CREATOR' AS STATUS, CAST(NULL AS VARCHAR(255)) AS CREATOR_POSITION, CAST(0 AS BIT) AS IS_CATEGORY_WORKFLOW,
			CAST(NULL AS INT) AS WORKFLOW_SEQ, CAST(NULL AS INT) AS ACTUAL_SEQ, CAST(NULL AS INT) AS POSITION_ID,
			CAST(NULL AS VARCHAR(255)) AS POSITION_NAME, CAST(NULL AS VARCHAR(255)) AS LABEL, CAST(0 AS BIT) AS IS_MANDATORY,
			CAST(NULL AS VARCHAR(50)) AS APPROVER, CAST(NULL AS VARCHAR(255)) AS APPROVER_NAME;
		RETURN;
	END

	SELECT @WORKFLOW_DOC_ID = WORKFLOW_DOC_ID, @IS_CATEGORY_WORKFLOW = IS_CATEGORY_WORKFLOW
	FROM dbo.fn_WorkflowDoc_FindHeader(@DOCUMENT_LEVEL, @DOCUMENT_ID, @CREATOR_LEVEL);

	IF @WORKFLOW_DOC_ID IS NULL
	BEGIN
		SELECT 'NO_WORKFLOW' AS STATUS, @CREATOR_POSITION AS CREATOR_POSITION, CAST(0 AS BIT) AS IS_CATEGORY_WORKFLOW,
			CAST(NULL AS INT) AS WORKFLOW_SEQ, CAST(NULL AS INT) AS ACTUAL_SEQ, CAST(NULL AS INT) AS POSITION_ID,
			CAST(NULL AS VARCHAR(255)) AS POSITION_NAME, CAST(NULL AS VARCHAR(255)) AS LABEL, CAST(0 AS BIT) AS IS_MANDATORY,
			CAST(NULL AS VARCHAR(50)) AS APPROVER, CAST(NULL AS VARCHAR(255)) AS APPROVER_NAME;
		RETURN;
	END

	;WITH S AS (
		SELECT *,
			CASE WHEN APPROVER IS NULL THEN NULL
				 ELSE ROW_NUMBER() OVER (PARTITION BY CASE WHEN APPROVER IS NULL THEN 0 ELSE 1 END ORDER BY WORKFLOW_SEQ) END AS ACTUAL_SEQ
		FROM dbo.fn_WorkflowDoc_Steps(@WORKFLOW_DOC_ID, @DOCUMENT_CREATOR, @DIVISION, @DEPARTMENT_ID, @SECTION_ID)
	)
	SELECT
		CASE
			WHEN S.IS_DUPLICATE = 1 THEN 'SAME'
			WHEN S.APPROVER IS NULL AND S.IS_MANDATORY = 1 THEN 'MISSING'
			WHEN S.APPROVER IS NULL THEN 'SKIP'
			WHEN S.ACTUAL_SEQ = 1 AND S.APPROVER = @DOCUMENT_CREATOR THEN 'AUTO'
			ELSE 'OK'
		END AS STATUS,
		@CREATOR_POSITION AS CREATOR_POSITION,
		@IS_CATEGORY_WORKFLOW AS IS_CATEGORY_WORKFLOW,
		S.WORKFLOW_SEQ,
		CAST(S.ACTUAL_SEQ AS INT) AS ACTUAL_SEQ,
		S.POSITION_ID,
		S.POSITION_NAME,
		S.LABEL,
		S.IS_MANDATORY,
		S.APPROVER,
		U.FULL_NAME AS APPROVER_NAME
	FROM S
	LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = S.APPROVER
	ORDER BY S.WORKFLOW_SEQ;
END
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO

-- 5. Columns and tables no longer used
EXEC (N'
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = ''UX_TB_M_DOCUMENT_SYSTEM_CODE_ACTIVE'' AND object_id = OBJECT_ID(''dbo.TB_M_DOCUMENT''))
	DROP INDEX UX_TB_M_DOCUMENT_SYSTEM_CODE_ACTIVE ON dbo.TB_M_DOCUMENT;
IF OBJECT_ID(''dbo.DF_TB_M_DOCUMENT_MGMT_SYSTEM'') IS NOT NULL ALTER TABLE dbo.TB_M_DOCUMENT DROP CONSTRAINT DF_TB_M_DOCUMENT_MGMT_SYSTEM;
ALTER TABLE dbo.TB_M_DOCUMENT         DROP COLUMN MGMT_SYSTEM;
ALTER TABLE dbo.TB_R_DOCUMENT         DROP COLUMN MGMT_SYSTEM, PARENT_DOCUMENT_CODE;
ALTER TABLE dbo.TB_R_DOCUMENT_HISTORY DROP COLUMN MGMT_SYSTEM, PARENT_DOCUMENT_CODE;
ALTER TABLE dbo.TB_M_WORKFLOW_DOC_D   DROP COLUMN ALT_POSITION_ID;
ALTER TABLE dbo.TB_R_APPROVAL_D       DROP COLUMN ALT_APPROVER;
-- one active category per code
CREATE UNIQUE INDEX UX_TB_M_DOCUMENT_CODE_ACTIVE ON dbo.TB_M_DOCUMENT (DOCUMENT_CODE) WHERE DELETE_FLAG = 0;
IF OBJECT_ID(''dbo.CK_TB_M_POSITION_APPROVER_SCOPE'') IS NOT NULL ALTER TABLE dbo.TB_M_POSITION DROP CONSTRAINT CK_TB_M_POSITION_APPROVER_SCOPE;
ALTER TABLE dbo.TB_M_POSITION ADD CONSTRAINT CK_TB_M_POSITION_APPROVER_SCOPE CHECK (APPROVER_SCOPE IN (''SECTION'', ''DEPARTMENT'', ''DIVISION'', ''COMPANY''));');
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
DROP FUNCTION IF EXISTS dbo.fn_User_IsDocumentControlFor;
DROP FUNCTION IF EXISTS dbo.fn_MgmtSystem_CreateDenied;
DROP FUNCTION IF EXISTS dbo.fn_MgmtSystem_SampleCode;
DROP FUNCTION IF EXISTS dbo.fn_MgmtSystem_NumberPattern;
DROP FUNCTION IF EXISTS dbo.fn_Document_IsParentable;
DROP TABLE IF EXISTS dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT;
DROP TABLE IF EXISTS dbo.TB_M_MGMT_SYSTEM_USER;
DROP TABLE IF EXISTS dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG;
DROP TABLE IF EXISTS dbo.TB_M_MGMT_SYSTEM;
DROP TABLE IF EXISTS dbo.TB_M_APPOINTMENT;
GO
IF @@ERROR <> 0 OR @@TRANCOUNT = 0 BEGIN IF @@TRANCOUNT > 0 ROLLBACK; SET NOEXEC ON; END
GO
COMMIT TRANSACTION;
PRINT 'QMS only: done.';
GO
SET NOEXEC OFF;
GO
IF COL_LENGTH('dbo.TB_R_DOCUMENT', 'MGMT_SYSTEM') IS NOT NULL PRINT 'QMS only: NOT applied - see the message above. Nothing was changed.';
GO
