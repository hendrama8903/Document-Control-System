-- =====================================================================
-- Document Numbering P11 (2026-12-17): a level's format can be unassigned.
--   A format from the Library is assigned to a level (Change Format) and can be released again
--   (Unassign Format, only while the level has no documents); a format no level uses can then be
--   deleted from the Library. A level without a format gives no number: sp_generate_doc_no says so.
--   * TB_M_NUMBER_LEVEL.FORMAT_CODE becomes NULL-able (NULL = no format assigned);
--   * run SQL/StoredProcedures/sp_generate_doc_no.sql after this script.
-- Idempotent - safe to run again. Run on DMS_NEW.
-- =====================================================================
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.TB_M_NUMBER_LEVEL') AND name = 'FORMAT_CODE' AND is_nullable = 0)
	ALTER TABLE dbo.TB_M_NUMBER_LEVEL ALTER COLUMN FORMAT_CODE VARCHAR(20) NULL;
GO
