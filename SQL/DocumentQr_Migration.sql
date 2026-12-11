-- Document QR code (request Hendra 2026-11-27).
-- A QR with the document number (and revision / copy number) is printed on every PDF page of a
-- document. Its place is set in Stamp Layout like the other stamps, as stamp type 'QR'.
-- Rows are optional: without a QR row the built-in position applies (StampLayoutService.BuiltInDefaults).

ALTER TABLE dbo.TB_M_STAMP_LAYOUT DROP CONSTRAINT CK_TB_M_STAMP_LAYOUT_TYPE;
ALTER TABLE dbo.TB_M_STAMP_LAYOUT ADD CONSTRAINT CK_TB_M_STAMP_LAYOUT_TYPE
    CHECK ([STAMP_TYPE] IN ('MASTER', 'CONTROLLED', 'UNCONTROLLED', 'OBSOLETE', 'QR'));

ALTER TABLE dbo.TB_R_DOCUMENT_STAMP_LAYOUT DROP CONSTRAINT CK_TB_R_DOCUMENT_STAMP_LAYOUT_TYPE;
ALTER TABLE dbo.TB_R_DOCUMENT_STAMP_LAYOUT ADD CONSTRAINT CK_TB_R_DOCUMENT_STAMP_LAYOUT_TYPE
    CHECK ([STAMP_TYPE] IN ('MASTER', 'CONTROLLED', 'UNCONTROLLED', 'OBSOLETE', 'QR'));
GO
