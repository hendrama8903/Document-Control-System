-- =====================================================================
-- Document Numbering P9 (2026-11-26): number formats as templates instead of five fixed patterns.
--
-- Until now the shape of a document number was written in code (fn_DocumentNumber_Prefix: a CASE of
-- five patterns; sequence always 3 digits, always last, after '/'). Now a format is data:
--   * TB_M_NUMBER_FORMAT: a template of tokens and literal text, e.g. {COMPANY}/{CATEGORY}/{YEAR}/{SEQ:3}.
--     Tokens: {COMPANY} {CATEGORY} {SYSTEM} {YEAR} {YY} {MONTH} {PROCESS} {DIVISION} {DEPARTMENT}
--     {SECTION} {PARENT} and {SEQ} / {SEQ:n} (n = 2..6 digits, default 3). LEVELS = the levels it may
--     be chosen for. The five former patterns are seeded as built-in formats with the SAME codes, so
--     TB_M_MGMT_SYSTEM.NUMBER_PATTERN_Ln and the pattern log keep working unchanged and every number
--     comes out exactly as before.
--   * fn_NumberFormat_Template(system, level): the template a system numbers a level with.
--   * fn_NumberFormat_Key(template, parts...): the counter key (TB_M_SEQUENCE.SEQ_CODE). A number
--     ending in "/{SEQ:3}" keeps the former key (the text before the '/': HMMI/PRO/K3L), so existing
--     counters continue. Any other shape keeps its sequence marker in the key ("HMMI/PDM/{#3}/2026"),
--     which also tells where the number goes and how many digits it has. NULL = a required part is
--     missing. {PARENT} is optional: without a parent it is left out with its separator.
--   * fn_NumberFormat_Compose(key, seq): the number. The sequence is padded, never cut (the former
--     RIGHT('000' + n, 3) turned 1000 into 000).
--   * fn_DocumentNumber_Prefix keeps its signature and now returns the key from the system's format.
-- Validation of a template (one {SEQ}, a {CATEGORY}, known tokens only, fits 25 characters) is in
-- Services/NumberFormatService. Idempotent - safe to run again. DMS_NEW; then deploy
-- sp_generate_doc_no, sp_DocumentMaintenance_Insert.
-- =====================================================================
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID('dbo.TB_M_NUMBER_FORMAT', 'U') IS NULL
	CREATE TABLE dbo.TB_M_NUMBER_FORMAT (
		FORMAT_CODE  VARCHAR(20)   NOT NULL CONSTRAINT PK_TB_M_NUMBER_FORMAT PRIMARY KEY,
		FORMAT_NAME  VARCHAR(100)  NOT NULL,
		TEMPLATE     VARCHAR(200)  NOT NULL,
		DESCRIPTION  VARCHAR(500)  NULL,
		LEVELS       VARCHAR(10)   NOT NULL CONSTRAINT DF_TB_M_NUMBER_FORMAT_LEVELS DEFAULT ('1,2,3,4'),
		IS_BUILTIN   BIT           NOT NULL CONSTRAINT DF_TB_M_NUMBER_FORMAT_BUILTIN DEFAULT (0),
		IS_ACTIVE    BIT           NOT NULL CONSTRAINT DF_TB_M_NUMBER_FORMAT_ACTIVE DEFAULT (1),
		SORT_NO      INT           NOT NULL CONSTRAINT DF_TB_M_NUMBER_FORMAT_SORT DEFAULT (100),
		CREATED_BY   VARCHAR(255)  NULL,
		CREATED_DT   DATETIME      NULL,
		CHANGED_BY   VARCHAR(255)  NULL,
		CHANGED_DT   DATETIME      NULL
	);
GO

-- the five former patterns, unchanged (same codes, same numbers, same levels)
MERGE dbo.TB_M_NUMBER_FORMAT AS T
USING (VALUES
	('COMPANY_YEAR',    'Company + year',          '{COMPANY}/{CATEGORY}/{YEAR}/{SEQ:3}',                 '1',       'Company, category and the year of the document date.', 1),
	('COMPANY_PROCESS', 'Company + process',       '{COMPANY}/{CATEGORY}/{PROCESS}/{SEQ:3}',              '2',       'Company, category and the process code chosen per document.', 2),
	('COMPANY_SYSTEM',  'Company + system code',   '{COMPANY}/{CATEGORY}/{SYSTEM}/{SEQ:3}',               '1,2,3,4', 'Company, category and the number code of the management system.', 3),
	('DEPARTMENT',      'Department based',        '{DIVISION}/{CATEGORY}-{DEPARTMENT}-{SECTION}/{SEQ:3}', '3,4',     'Division, category, department and section of the document.', 4),
	('PARENT',          'Under a parent document', '{COMPANY}/{CATEGORY}/{SYSTEM}/{PARENT}/{SEQ:3}',      '4',       'A form numbered under its parent procedure (category and number of the parent).', 5)
) AS S (CODE, NAME, TPL, LEVELS, DESCR, SORT)
ON T.FORMAT_CODE = S.CODE
WHEN NOT MATCHED THEN
	INSERT (FORMAT_CODE, FORMAT_NAME, TEMPLATE, DESCRIPTION, LEVELS, IS_BUILTIN, IS_ACTIVE, SORT_NO, CREATED_BY, CREATED_DT)
	VALUES (S.CODE, S.NAME, S.TPL, S.DESCR, S.LEVELS, 1, 1, S.SORT, 'migration', GETDATE());
GO

-- the template a system numbers a level with (its format; the QMS default when unknown)
CREATE OR ALTER FUNCTION dbo.fn_NumberFormat_Template (@MGMT_SYSTEM VARCHAR(10), @LEVEL INT)
RETURNS VARCHAR(200)
AS
BEGIN
	RETURN (SELECT TEMPLATE FROM dbo.TB_M_NUMBER_FORMAT WHERE FORMAT_CODE = dbo.fn_MgmtSystem_NumberPattern(@MGMT_SYSTEM, @LEVEL));
END
GO

-- The counter key of a number (see the header). NULL when a required part is missing or the
-- template is not valid.
CREATE OR ALTER FUNCTION dbo.fn_NumberFormat_Key (
	@TEMPLATE VARCHAR(200), @COMPANY VARCHAR(50), @CATEGORY VARCHAR(50), @SYSTEM VARCHAR(50), @DATE DATE,
	@PROCESS VARCHAR(50), @DIVISION VARCHAR(50), @DEPARTMENT VARCHAR(50), @SECTION VARCHAR(50), @PARENT_PART VARCHAR(50))
RETURNS VARCHAR(100)
AS
BEGIN
	IF NULLIF(@TEMPLATE, '') IS NULL RETURN NULL;
	DECLARE @R VARCHAR(400) = @TEMPLATE, @P INT, @E INT, @W INT, @TOKEN VARCHAR(20);

	-- required parts
	IF CHARINDEX('{COMPANY}', @R) > 0    BEGIN IF NULLIF(@COMPANY, '') IS NULL RETURN NULL;    SET @R = REPLACE(@R, '{COMPANY}', @COMPANY); END
	IF CHARINDEX('{CATEGORY}', @R) > 0   BEGIN IF NULLIF(@CATEGORY, '') IS NULL RETURN NULL;   SET @R = REPLACE(@R, '{CATEGORY}', @CATEGORY); END
	IF CHARINDEX('{SYSTEM}', @R) > 0     BEGIN IF NULLIF(@SYSTEM, '') IS NULL RETURN NULL;     SET @R = REPLACE(@R, '{SYSTEM}', @SYSTEM); END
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

	-- optional parent: without one, the token goes with the separator before it (or after it, at the start)
	SET @P = CHARINDEX('{PARENT}', @R);
	IF @P > 0
	BEGIN
		IF NULLIF(@PARENT_PART, '') IS NOT NULL SET @R = REPLACE(@R, '{PARENT}', @PARENT_PART);
		ELSE IF @P > 1 AND SUBSTRING(@R, @P - 1, 1) IN ('/', '-', '.', '_') SET @R = STUFF(@R, @P - 1, 9, '');
		ELSE IF SUBSTRING(@R, @P + 8, 1) IN ('/', '-', '.', '_') SET @R = STUFF(@R, @P, 9, '');
		ELSE SET @R = STUFF(@R, @P, 8, '');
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

-- The number from a counter key and a sequence: padded to its digits, never cut.
CREATE OR ALTER FUNCTION dbo.fn_NumberFormat_Compose (@KEY VARCHAR(100), @SEQ INT)
RETURNS VARCHAR(100)
AS
BEGIN
	IF @KEY IS NULL OR @SEQ IS NULL RETURN NULL;
	DECLARE @P INT = CHARINDEX('{#', @KEY), @E INT, @W INT = 3, @N VARCHAR(10) = CAST(@SEQ AS VARCHAR(10));
	IF @P > 0
	BEGIN
		SET @E = CHARINDEX('}', @KEY, @P);
		SET @W = TRY_CAST(SUBSTRING(@KEY, @P + 2, @E - @P - 2) AS INT);
	END
	IF LEN(@N) < @W SET @N = RIGHT(REPLICATE('0', @W) + @N, @W);
	RETURN CASE WHEN @P > 0 THEN STUFF(@KEY, @P, @E - @P + 1, @N) ELSE @KEY + '/' + @N END;
END
GO

-- The counter key of a new number of a system and level (signature kept from P2; it returned the
-- text before "/001" and now the key of the system's format - the same text for the former shape).
CREATE OR ALTER FUNCTION dbo.fn_DocumentNumber_Prefix (
	@LEVEL INT, @MGMT_SYSTEM VARCHAR(10), @COMPANY_CODE VARCHAR(50), @DOC_CODE VARCHAR(50),
	@PROCESS_CODE VARCHAR(50), @DIVISION VARCHAR(50), @DEPARTMENT_CODE VARCHAR(50),
	@SECTION_CODE VARCHAR(50), @DOCUMENT_DATE DATE, @PARENT_CODE VARCHAR(50))
RETURNS VARCHAR(100)
AS
BEGIN
	DECLARE @TPL VARCHAR(200) = dbo.fn_NumberFormat_Template(@MGMT_SYSTEM, @LEVEL);
	DECLARE @NUM VARCHAR(10) = (SELECT NULLIF(NUMBER_CODE, '') FROM dbo.TB_M_MGMT_SYSTEM
	                            WHERE MGMT_SYSTEM_CODE = ISNULL(NULLIF(@MGMT_SYSTEM, ''), 'QMS'));
	DECLARE @PARENT_PART VARCHAR(30) = NULL;

	IF CHARINDEX('{PARENT}', @TPL) > 0 AND NULLIF(@PARENT_CODE, '') IS NOT NULL
	BEGIN
		-- the parent's category code and the last segment of its number (HMMI/PRO/K3L/001 -> PRO-001)
		SELECT TOP 1 @PARENT_PART = C.DOCUMENT_CODE + '-' + RIGHT(D.DOCUMENT_CODE, CHARINDEX('/', REVERSE(D.DOCUMENT_CODE)) - 1)
		FROM dbo.TB_R_DOCUMENT D JOIN dbo.TB_M_DOCUMENT C ON C.DOCUMENT_ID = D.DOCUMENT_ID
		WHERE D.DOCUMENT_CODE = @PARENT_CODE AND ISNULL(D.DELETE_FLAG, 0) = 0 AND CHARINDEX('/', D.DOCUMENT_CODE) > 0
		ORDER BY D.REVISION DESC;
		IF @PARENT_PART IS NULL RETURN NULL;
	END

	RETURN dbo.fn_NumberFormat_Key(@TPL, @COMPANY_CODE, @DOC_CODE, @NUM, @DOCUMENT_DATE, @PROCESS_CODE,
		@DIVISION, @DEPARTMENT_CODE, @SECTION_CODE, @PARENT_PART);
END
GO
