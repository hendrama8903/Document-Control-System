-- =====================================================================
-- How the approval sheet (Lembar Pengesahan) of a Document Category is printed
-- (request Hendra 2026-12-15). Set per category in Document Category:
--   SHEET  the category template has its own approval sheet (PDM, PRO): that sheet of the
--          template is printed in the PDF, replacing the file's own approval sheet (or after
--          the first page when the file has none); the signature boxes of the file are not read
--   FORM   the signature boxes are part of the form (SOP, IK, WI, ...): found in the file
--          (DCS_ markers, or put automatically from the template); not found = Save refused
--   NONE   no signature: the file is printed as it is (was: "Level 4 = unsigned" in code)
-- Empty = FORM, or NONE for Level 4 (Services/ApprovalSheetModeService).
-- Read and written by Services/ApprovalSheetModeService (not a property of DocumentMaster, which
-- several SPs read through FromSqlRaw).
--
-- Run this file, then SQL/StoredProcedures/sp_DocumentMaster_SearchWithStatus.sql.
-- =====================================================================
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

IF COL_LENGTH('dbo.TB_M_DOCUMENT', 'APPROVAL_SHEET_MODE') IS NULL
    ALTER TABLE dbo.TB_M_DOCUMENT ADD APPROVAL_SHEET_MODE VARCHAR(10) NULL;
GO

UPDATE dbo.TB_M_DOCUMENT
SET APPROVAL_SHEET_MODE = CASE
        WHEN [LEVEL] = 4 THEN 'NONE'
        WHEN DOCUMENT_CODE IN ('PDM', 'PRO') THEN 'SHEET'
        ELSE 'FORM' END
WHERE APPROVAL_SHEET_MODE IS NULL;
GO

SELECT DOCUMENT_CODE, [LEVEL], APPROVAL_SHEET_MODE FROM dbo.TB_M_DOCUMENT
WHERE ISNULL(DELETE_FLAG, 0) <> 2 ORDER BY [LEVEL], DOCUMENT_CODE;
GO
