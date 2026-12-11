-- Revision after a P4D rejection (2026-12-10, Hendra): the revision number only goes up once QMS
-- accepted the current revision in P4D. A correction of a rejected revision keeps its number, so for
-- a while two active rows share (DOCUMENT_CODE, REVISION): the rejected one and its correction.
--
-- UX_TB_R_DOCUMENT_DocumentCode_Revision_Active (DocumentMaintenance_ManualNumbering_RaceConditionFix.sql)
-- guards new documents against getting the same number at the same moment. It now covers new
-- documents (DOCUMENT_TYPE '01') only; revisions are guarded in sp_DocumentMaintenance_Insert by
-- sp_getapplock on the document number and the "a revision is already pending" check.
--
-- Run before deploying, then run StoredProcedures\sp_DocumentMaintenance_Insert.sql and
-- StoredProcedures\sp_DocumentMaintenance_SupersedeRevision.sql. Safe to run again.
SET QUOTED_IDENTIFIER ON;
GO

IF EXISTS (SELECT 1 FROM sys.indexes
           WHERE object_id = OBJECT_ID('dbo.TB_R_DOCUMENT') AND name = 'UX_TB_R_DOCUMENT_DocumentCode_Revision_Active'
             AND ISNULL(filter_definition, '') NOT LIKE '%DOCUMENT_TYPE%')
    DROP INDEX UX_TB_R_DOCUMENT_DocumentCode_Revision_Active ON dbo.TB_R_DOCUMENT;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID('dbo.TB_R_DOCUMENT') AND name = 'UX_TB_R_DOCUMENT_DocumentCode_Revision_Active')
    CREATE UNIQUE INDEX UX_TB_R_DOCUMENT_DocumentCode_Revision_Active
    ON dbo.TB_R_DOCUMENT (DOCUMENT_CODE, REVISION)
    WHERE DELETE_FLAG = 0 AND DOCUMENT_TYPE = '01';
GO
