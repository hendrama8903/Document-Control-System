-- =====================================================================================================
-- Document Numbering P12 (2026-12-17): a document category may have its own number format
--
-- Why: the QMS numbering guideline QAD/ACU-QPA-03/004 Rev. 1 numbers two categories of the same level
-- differently - Level 2 Prosedur HMMI/PRO/PR/001 (with the process group) and Level 2 SIPOCORR
-- HMMI/SPR/001 (without). Until now a format belonged to a whole level.
--
-- What:
--   * TB_M_NUMBER_CATEGORY: the format of a category, when it differs from its level's (no row = the level's).
--   * TB_M_NUMBER_CATEGORY_LOG: every assign / release with its reason.
--   * fn_NumberCategory_Format(level, category): the category's own format, else the level's.
--   * fn_NumberFormat_TemplateFor(level, category): its template.
--   * fn_DocumentNumber_Prefix keeps its signature and now uses the category's format first, so
--     sp_generate_doc_no and sp_DocumentMaintenance_GetManualNoPrefix follow without change.
--   * sp_generate_doc_no / sp_DocumentMaintenance_Insert: see SQL/StoredProcedures (deploy them after this).
-- Safe to run again.
-- =====================================================================================================
SET NOCOUNT ON;
GO

IF OBJECT_ID('dbo.TB_M_NUMBER_CATEGORY', 'U') IS NULL
    CREATE TABLE dbo.TB_M_NUMBER_CATEGORY (
        DOCUMENT_CODE VARCHAR(50) NOT NULL CONSTRAINT PK_TB_M_NUMBER_CATEGORY PRIMARY KEY,
        FORMAT_CODE   VARCHAR(20) NOT NULL,
        CHANGED_BY    VARCHAR(50) NULL,
        CHANGED_DT    DATETIME    NOT NULL CONSTRAINT DF_TB_M_NUMBER_CATEGORY_DT DEFAULT GETDATE()
    );
GO

IF OBJECT_ID('dbo.TB_M_NUMBER_CATEGORY_LOG', 'U') IS NULL
    CREATE TABLE dbo.TB_M_NUMBER_CATEGORY_LOG (
        LOG_ID        INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_TB_M_NUMBER_CATEGORY_LOG PRIMARY KEY,
        DOCUMENT_CODE VARCHAR(50)  NOT NULL,
        OLD_FORMAT    VARCHAR(20)  NULL,      -- NULL = it followed its level
        NEW_FORMAT    VARCHAR(20)  NULL,      -- NULL = back to its level
        REASON        VARCHAR(500) NOT NULL,
        DOCUMENTS     INT          NOT NULL CONSTRAINT DF_TB_M_NUMBER_CATEGORY_LOG_DOCS DEFAULT 0,
        CHANGED_BY    VARCHAR(50)  NULL,
        CHANGED_DT    DATETIME     NOT NULL CONSTRAINT DF_TB_M_NUMBER_CATEGORY_LOG_DT DEFAULT GETDATE()
    );
GO

-- the format a category is numbered with: its own, else its level's (Level 1-4 only)
CREATE OR ALTER FUNCTION dbo.fn_NumberCategory_Format (@LEVEL INT, @DOC_CODE VARCHAR(50))
RETURNS VARCHAR(20)
AS
BEGIN
	IF @LEVEL IS NULL OR @LEVEL NOT BETWEEN 1 AND 4 RETURN NULL;
	RETURN ISNULL((SELECT FORMAT_CODE FROM dbo.TB_M_NUMBER_CATEGORY WHERE DOCUMENT_CODE = @DOC_CODE),
	              dbo.fn_NumberLevel_Format(@LEVEL));
END
GO

-- the template a category is numbered with
CREATE OR ALTER FUNCTION dbo.fn_NumberFormat_TemplateFor (@LEVEL INT, @DOC_CODE VARCHAR(50))
RETURNS VARCHAR(200)
AS
BEGIN
	RETURN (SELECT TEMPLATE FROM dbo.TB_M_NUMBER_FORMAT WHERE FORMAT_CODE = dbo.fn_NumberCategory_Format(@LEVEL, @DOC_CODE));
END
GO

-- The counter key of a new number: the category's format first (P12), else the level's.
CREATE OR ALTER FUNCTION dbo.fn_DocumentNumber_Prefix (
	@LEVEL INT, @COMPANY_CODE VARCHAR(50), @DOC_CODE VARCHAR(50),
	@PROCESS_CODE VARCHAR(50), @DIVISION VARCHAR(50), @DEPARTMENT_CODE VARCHAR(50),
	@SECTION_CODE VARCHAR(50), @DOCUMENT_DATE DATE)
RETURNS VARCHAR(100)
AS
BEGIN
	RETURN dbo.fn_NumberFormat_Key(dbo.fn_NumberFormat_TemplateFor(@LEVEL, @DOC_CODE), @COMPANY_CODE, @DOC_CODE, @DOCUMENT_DATE, @PROCESS_CODE,
		@DIVISION, @DEPARTMENT_CODE, @SECTION_CODE);
END
GO

PRINT 'P12 done: TB_M_NUMBER_CATEGORY(_LOG), fn_NumberCategory_Format, fn_NumberFormat_TemplateFor, fn_DocumentNumber_Prefix.';
GO
