-- =====================================================================
-- Management System P7 (2026-11-25): effective date of a number pattern change.
--
-- Best practice (Hendra 2026-11-25): a new numbering format starts on the date the revised numbering
-- guideline takes effect, not the moment someone saves it. A change in Document Numbering may now
-- carry a future effective date:
--   * TB_M_MGMT_SYSTEM_PATTERN_LOG.EFFECTIVE_DATE / STATUS: APPLIED (in force), SCHEDULED (waits for
--     its date) or CANCELLED (withdrawn before its date, with who and when). Rows before P7 = APPLIED
--     on the day they were saved.
--   * fn_MgmtSystem_NumberPattern: a SCHEDULED change whose date has come is the pattern from that
--     day on, before anyone moves it into TB_M_MGMT_SYSTEM (MgmtSystemService.ApplyDuePatterns does
--     that when the page or the form reads the patterns). So numbering switches exactly on the date.
-- One scheduled change per system at a time. Idempotent - safe to run again. DMS_NEW.
-- =====================================================================
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF COL_LENGTH('dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG', 'EFFECTIVE_DATE') IS NULL
	ALTER TABLE dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG ADD EFFECTIVE_DATE DATE NULL;
IF COL_LENGTH('dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG', 'STATUS') IS NULL
	ALTER TABLE dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG ADD STATUS VARCHAR(10) NULL;
IF COL_LENGTH('dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG', 'CANCELLED_BY') IS NULL
	ALTER TABLE dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG ADD CANCELLED_BY VARCHAR(255) NULL, CANCELLED_DT DATETIME NULL;
GO
UPDATE dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG
SET STATUS = ISNULL(STATUS, 'APPLIED'), EFFECTIVE_DATE = ISNULL(EFFECTIVE_DATE, CAST(CHANGED_DT AS DATE))
WHERE STATUS IS NULL OR EFFECTIVE_DATE IS NULL;
GO
-- no filtered index: a session with QUOTED_IDENTIFIER OFF (sqlcmd, older procedures) could not write the table; it stays small
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_TB_M_MGMT_SYSTEM_PATTERN_LOG_SCHEDULED')
	DROP INDEX IX_TB_M_MGMT_SYSTEM_PATTERN_LOG_SCHEDULED ON dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG;
GO

-- The pattern a system numbers a level with (Level 1-4; other levels: NULL = no number).
-- NULL / unknown system = the QMS pattern. A scheduled change whose date has come counts (P7).
CREATE OR ALTER FUNCTION dbo.fn_MgmtSystem_NumberPattern (@MGMT_SYSTEM VARCHAR(10), @LEVEL INT)
RETURNS VARCHAR(20)
AS
BEGIN
	DECLARE @P VARCHAR(20), @NUM VARCHAR(10), @DUE VARCHAR(200);
	SET @MGMT_SYSTEM = ISNULL(NULLIF(@MGMT_SYSTEM, ''), 'QMS');
	SELECT @NUM = NULLIF(NUMBER_CODE, ''),
	       @P = NULLIF(CASE @LEVEL WHEN 1 THEN NUMBER_PATTERN_L1 WHEN 2 THEN NUMBER_PATTERN_L2
	                               WHEN 3 THEN NUMBER_PATTERN_L3 WHEN 4 THEN NUMBER_PATTERN_L4 END, '')
	FROM dbo.TB_M_MGMT_SYSTEM WHERE MGMT_SYSTEM_CODE = @MGMT_SYSTEM;

	-- a scheduled change in force (NEW_PATTERNS = "L1,L2,L3,L4")
	IF @LEVEL BETWEEN 1 AND 4
	BEGIN
		SELECT TOP 1 @DUE = NEW_PATTERNS FROM dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG
		WHERE MGMT_SYSTEM_CODE = @MGMT_SYSTEM AND STATUS = 'SCHEDULED' AND EFFECTIVE_DATE <= CAST(GETDATE() AS DATE)
		ORDER BY EFFECTIVE_DATE DESC, LOG_ID DESC;
		IF @DUE IS NOT NULL
			SET @P = ISNULL(NULLIF(PARSENAME(REPLACE(@DUE, ',', '.'), 5 - @LEVEL), ''), @P);
	END

	-- not set: the behaviour before P2
	IF @P IS NULL
		SET @P = CASE
			WHEN @LEVEL = 1 THEN CASE WHEN @NUM IS NULL THEN 'COMPANY_YEAR' ELSE 'COMPANY_SYSTEM' END
			WHEN @LEVEL = 2 THEN CASE WHEN @NUM IS NULL THEN 'COMPANY_PROCESS' ELSE 'COMPANY_SYSTEM' END
			WHEN @LEVEL IN (3, 4) THEN 'DEPARTMENT' END;
	RETURN @P;
END
GO
