-- =====================================================================
-- Document Numbering P10 (2026-12-16): the page becomes two tabs, Number and Library. The Number grid
-- holds one row per counter (level, document type, format, last number ...) with Set Number, Reset,
-- Delete and History per row.
--   * function MSEQUENCE-DELETE (menu M00002-09) - who may delete a counter that no document carries
--     (it starts again at 1 with the next document of that prefix). Given to DMS-ADMIN; other roles can
--     be granted it in Role settings.
--   * TB_M_SEQUENCE_LOG.ACTION already holds EDIT / RESET; DELETE (6 characters) fits the column.
-- Idempotent - safe to run again. Run on DMS_NEW.
-- =====================================================================
INSERT INTO dbo.TB_M_FUNCTION (FUNCTION_ID, MENU_ID, FUNCTION_NAME, FUNCTION_DESC, CREATED_BY, CREATED_DT, DELETE_FLAG)
SELECT 'MSEQUENCE-DELETE', 'M00002-09', 'Delete Sequence', 'Delete a document number counter that no document carries', 'dms.admin', GETDATE(), 0
WHERE NOT EXISTS (SELECT 1 FROM dbo.TB_M_FUNCTION WHERE FUNCTION_ID = 'MSEQUENCE-DELETE');

INSERT INTO dbo.TB_M_AUTH_FUNCTION (ROLE_ID, FUNCTION_ID, CREATED_BY, CREATED_DT)
SELECT 'DMS-ADMIN', 'MSEQUENCE-DELETE', 'dms.admin', GETDATE()
WHERE NOT EXISTS (SELECT 1 FROM dbo.TB_M_AUTH_FUNCTION WHERE ROLE_ID = 'DMS-ADMIN' AND FUNCTION_ID = 'MSEQUENCE-DELETE');
GO
