-- QMS markup on a P4D registration (2026-12-10, Hendra): while checking a registered document,
-- Document Control marks it up in the DCS viewer (pen, highlight, box, note) instead of on paper.
-- One row per mark; the PDF itself is never changed. The registrant sees the marks when the
-- registration is rejected, and they stay with the revision in the history.
-- Run before deploying (after P4D_RejectedBy_Migration.sql). Safe to run again.
IF OBJECT_ID('dbo.TB_R_P4D_MARKUP', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.TB_R_P4D_MARKUP (
        MARK_ID                 INT IDENTITY(1, 1) NOT NULL PRIMARY KEY,
        DOCUMENT_CTRL_ID        INT NOT NULL,
        DOCUMENT_TRANSACTION_ID INT NULL,
        PAGE_NO                 INT NOT NULL,
        KIND                    VARCHAR(10) NOT NULL,      -- PEN / HIGHLIGHT / BOX / NOTE
        COLOR                   VARCHAR(9) NOT NULL,       -- #RRGGBB
        DATA                    VARCHAR(MAX) NOT NULL,     -- JSON points, 0..1 of the unrotated page
        NOTE_TEXT               NVARCHAR(500) NULL,
        DELETE_FLAG             BIT NOT NULL CONSTRAINT DF_TB_R_P4D_MARKUP_DELETE DEFAULT (0),
        CREATED_BY              VARCHAR(50) NOT NULL,
        CREATED_DT              DATETIME NOT NULL CONSTRAINT DF_TB_R_P4D_MARKUP_CREATED DEFAULT (GETDATE()),
        DELETED_BY              VARCHAR(50) NULL,
        DELETED_DT              DATETIME NULL
    );
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_TB_R_P4D_MARKUP_CTRL' AND object_id = OBJECT_ID('dbo.TB_R_P4D_MARKUP'))
    CREATE INDEX IX_TB_R_P4D_MARKUP_CTRL ON dbo.TB_R_P4D_MARKUP (DOCUMENT_CTRL_ID, DELETE_FLAG);
GO
