-- =====================================================================
-- Document Numbering P8 (2026-11-25): a reason and a log for every counter change.
--
-- Document Numbering was redesigned (tabs Number Format / Counters / Number Mapping). A counter
-- (TB_M_SEQUENCE, the last number used per prefix) may be:
--   * EDIT  - raised (MSEQUENCE-EDIT): skip numbers, e.g. to continue from a paper register;
--   * RESET - lowered (MSEQUENCE-RESET), never below the highest number a document of that prefix
--             already carries, so no number can be given twice.
-- Both need a reason and are logged here (before P8 only sp_WriteLog kept a technical line, and the
-- Edit dialog could even rename the prefix - no longer offered). Logic: Services/NumberCounterService.
-- Idempotent - safe to run again. DMS_NEW.
-- =====================================================================
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID('dbo.TB_M_SEQUENCE_LOG', 'U') IS NULL
	CREATE TABLE dbo.TB_M_SEQUENCE_LOG (
		LOG_ID     INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_TB_M_SEQUENCE_LOG PRIMARY KEY,
		SEQ_TYPE   VARCHAR(50)   NOT NULL,
		SEQ_CODE   VARCHAR(50)   NOT NULL,
		ACTION     VARCHAR(10)   NOT NULL,   -- EDIT / RESET
		OLD_NO     INT           NULL,
		NEW_NO     INT           NULL,
		REASON     VARCHAR(500)  NOT NULL,
		CHANGED_BY VARCHAR(255)  NULL,
		CHANGED_DT DATETIME      NOT NULL CONSTRAINT DF_TB_M_SEQUENCE_LOG_DT DEFAULT (GETDATE())
	);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_TB_M_SEQUENCE_LOG_CODE' AND object_id = OBJECT_ID('dbo.TB_M_SEQUENCE_LOG'))
	CREATE INDEX IX_TB_M_SEQUENCE_LOG_CODE ON dbo.TB_M_SEQUENCE_LOG (SEQ_TYPE, SEQ_CODE, LOG_ID);
GO
