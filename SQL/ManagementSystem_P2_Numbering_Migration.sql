-- =====================================================================
-- Management System P2 (2026-11-20): the document number pattern of each level is set per
-- system in Master Data > Management System, instead of being fixed in the generator.
--
--   COMPANY_YEAR     HMMI/PDM/2026/001            (QMS Level 1)
--   COMPANY_PROCESS  HMMI/PRO/<process>/001       (QMS Level 2)
--   COMPANY_SYSTEM   HMMI/SOP/K3L/001             (K3L / ENV Level 1-3: the system's number code)
--   DEPARTMENT       ITD/SOP-APP-02/001           (QMS Level 3-4: division / department / section)
--   PARENT           HMMI/FR/K3L/PRO-001/001      (K3L / ENV Level 4: from the chosen parent document)
--                    HMMI/FR/K3L/001              (the same level without a parent: the parent is optional)
--
-- NULL = the behaviour before P2 (Level 1-2: the number code when the system has one, else the
-- year / process code; Level 3-4: department), so a system saved before P2 numbers as before.
-- A number never changes once given: a new pattern applies to new documents only.
-- Also adds PARENT_DOCUMENT_CODE (TB_R_DOCUMENT and _HISTORY): the parent of a Level 4 form.
-- Idempotent - safe to run again. Run on DMS_NEW, then deploy the stored procedures listed in
-- the commit (sp_generate_doc_no, sp_DocumentMaintenance_Insert, _GetManualNoPrefix,
-- _SupersedeRevision).
-- =====================================================================
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF COL_LENGTH('dbo.TB_M_MGMT_SYSTEM', 'NUMBER_PATTERN_L1') IS NULL
	ALTER TABLE dbo.TB_M_MGMT_SYSTEM ADD
		NUMBER_PATTERN_L1 VARCHAR(20) NULL,
		NUMBER_PATTERN_L2 VARCHAR(20) NULL,
		NUMBER_PATTERN_L3 VARCHAR(20) NULL,
		NUMBER_PATTERN_L4 VARCHAR(20) NULL;
GO

IF COL_LENGTH('dbo.TB_R_DOCUMENT', 'PARENT_DOCUMENT_CODE') IS NULL
	ALTER TABLE dbo.TB_R_DOCUMENT ADD PARENT_DOCUMENT_CODE VARCHAR(25) NULL;
IF COL_LENGTH('dbo.TB_R_DOCUMENT_HISTORY', 'PARENT_DOCUMENT_CODE') IS NULL
	ALTER TABLE dbo.TB_R_DOCUMENT_HISTORY ADD PARENT_DOCUMENT_CODE VARCHAR(25) NULL;
GO

-- Patterns per the guidelines: QMS unchanged; K3L (SHE/ACU-SFH-01/004) and EMS
-- (SHE/ACU-ENV-02/003) company + system code, Level 4 from the parent; SMK3 has no guideline
-- here and is archived, so it keeps the behaviour it had. Only fills patterns not set yet.
UPDATE S SET
	NUMBER_PATTERN_L1 = ISNULL(S.NUMBER_PATTERN_L1, V.L1),
	NUMBER_PATTERN_L2 = ISNULL(S.NUMBER_PATTERN_L2, V.L2),
	NUMBER_PATTERN_L3 = ISNULL(S.NUMBER_PATTERN_L3, V.L3),
	NUMBER_PATTERN_L4 = ISNULL(S.NUMBER_PATTERN_L4, V.L4)
FROM dbo.TB_M_MGMT_SYSTEM S
JOIN (VALUES
	('QMS',  'COMPANY_YEAR',   'COMPANY_PROCESS', 'DEPARTMENT',     'DEPARTMENT'),
	('K3L',  'COMPANY_SYSTEM', 'COMPANY_SYSTEM',  'COMPANY_SYSTEM', 'PARENT'),
	('EMS',  'COMPANY_SYSTEM', 'COMPANY_SYSTEM',  'COMPANY_SYSTEM', 'PARENT'),
	('ENV',  'COMPANY_SYSTEM', 'COMPANY_SYSTEM',  'COMPANY_SYSTEM', 'PARENT'),
	('SMK3', 'COMPANY_SYSTEM', 'COMPANY_SYSTEM',  'DEPARTMENT',     'DEPARTMENT')
) AS V (CODE, L1, L2, L3, L4) ON V.CODE = S.MGMT_SYSTEM_CODE;
GO

-- The pattern a system numbers a level with (Level 1-4; other levels: NULL = no number).
-- NULL / unknown system = the QMS pattern.
CREATE OR ALTER FUNCTION dbo.fn_MgmtSystem_NumberPattern (@MGMT_SYSTEM VARCHAR(10), @LEVEL INT)
RETURNS VARCHAR(20)
AS
BEGIN
	DECLARE @P VARCHAR(20), @NUM VARCHAR(10);
	SELECT @NUM = NULLIF(NUMBER_CODE, ''),
	       @P = NULLIF(CASE @LEVEL WHEN 1 THEN NUMBER_PATTERN_L1 WHEN 2 THEN NUMBER_PATTERN_L2
	                               WHEN 3 THEN NUMBER_PATTERN_L3 WHEN 4 THEN NUMBER_PATTERN_L4 END, '')
	FROM dbo.TB_M_MGMT_SYSTEM WHERE MGMT_SYSTEM_CODE = ISNULL(NULLIF(@MGMT_SYSTEM, ''), 'QMS');
	-- not set: the behaviour before P2
	IF @P IS NULL
		SET @P = CASE
			WHEN @LEVEL = 1 THEN CASE WHEN @NUM IS NULL THEN 'COMPANY_YEAR' ELSE 'COMPANY_SYSTEM' END
			WHEN @LEVEL = 2 THEN CASE WHEN @NUM IS NULL THEN 'COMPANY_PROCESS' ELSE 'COMPANY_SYSTEM' END
			WHEN @LEVEL IN (3, 4) THEN 'DEPARTMENT' END;
	RETURN @P;
END
GO

-- The number without its 3-digit sequence, e.g. HMMI/FR/K3L/PRO-001. NULL when a part the
-- pattern needs is missing (the caller reports it). @PARENT_CODE: the parent document of a
-- PARENT-pattern level; its part is the parent's category code + its sequence (PRO-001).
CREATE OR ALTER FUNCTION dbo.fn_DocumentNumber_Prefix (
	@LEVEL INT, @MGMT_SYSTEM VARCHAR(10), @COMPANY_CODE VARCHAR(50), @DOC_CODE VARCHAR(50),
	@PROCESS_CODE VARCHAR(50), @DIVISION VARCHAR(50), @DEPARTMENT_CODE VARCHAR(50),
	@SECTION_CODE VARCHAR(50), @DOCUMENT_DATE DATE, @PARENT_CODE VARCHAR(50))
RETURNS VARCHAR(50)
AS
BEGIN
	DECLARE @P VARCHAR(20) = dbo.fn_MgmtSystem_NumberPattern(@MGMT_SYSTEM, @LEVEL);
	DECLARE @NUM VARCHAR(10) = (SELECT NULLIF(NUMBER_CODE, '') FROM dbo.TB_M_MGMT_SYSTEM
	                            WHERE MGMT_SYSTEM_CODE = ISNULL(NULLIF(@MGMT_SYSTEM, ''), 'QMS'));
	DECLARE @PARENT_PART VARCHAR(30) = NULL;

	IF @P = 'PARENT' AND NULLIF(@PARENT_CODE, '') IS NOT NULL
	BEGIN
		-- the parent's category code and the last segment of its number (HMMI/PRO/K3L/001 -> PRO-001)
		SELECT TOP 1 @PARENT_PART = C.DOCUMENT_CODE + '-' + RIGHT(D.DOCUMENT_CODE, CHARINDEX('/', REVERSE(D.DOCUMENT_CODE)) - 1)
		FROM dbo.TB_R_DOCUMENT D JOIN dbo.TB_M_DOCUMENT C ON C.DOCUMENT_ID = D.DOCUMENT_ID
		WHERE D.DOCUMENT_CODE = @PARENT_CODE AND ISNULL(D.DELETE_FLAG, 0) = 0 AND CHARINDEX('/', D.DOCUMENT_CODE) > 0
		ORDER BY D.REVISION DESC;
		IF @PARENT_PART IS NULL RETURN NULL;
	END

	RETURN CASE @P
		WHEN 'COMPANY_YEAR'    THEN @COMPANY_CODE + '/' + @DOC_CODE + '/' + CAST(YEAR(@DOCUMENT_DATE) AS VARCHAR(4))
		WHEN 'COMPANY_PROCESS' THEN @COMPANY_CODE + '/' + @DOC_CODE + '/' + NULLIF(@PROCESS_CODE, '')
		WHEN 'COMPANY_SYSTEM'  THEN @COMPANY_CODE + '/' + @DOC_CODE + '/' + @NUM
		WHEN 'PARENT'          THEN @COMPANY_CODE + '/' + @DOC_CODE + '/' + @NUM + ISNULL('/' + @PARENT_PART, '')
		WHEN 'DEPARTMENT'      THEN @DIVISION + '/' + @DOC_CODE + '-' + @DEPARTMENT_CODE + '-' + NULLIF(@SECTION_CODE, '')
	END;
END
GO

-- May a document be the parent of a new form (P2)? It has an approved / published revision, or it
-- is a new document still awaiting approval (revision 0), so a procedure and its forms can be
-- prepared together. A revision in progress or rejected does not take that away.
CREATE OR ALTER FUNCTION dbo.fn_Document_IsParentable (@DOCUMENT_CODE VARCHAR(50))
RETURNS BIT
AS
BEGIN
	RETURN CASE WHEN EXISTS (
		SELECT 1 FROM dbo.TB_R_DOCUMENT
		WHERE DOCUMENT_CODE = @DOCUMENT_CODE AND ISNULL(DELETE_FLAG, 0) = 0
		  AND (STATUS IN ('1', '5') OR (STATUS = '0' AND REVISION = 0))) THEN 1 ELSE 0 END;
END
GO
