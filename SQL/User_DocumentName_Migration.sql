-- Name on Documents (2026-11-26): the name printed in the signature boxes (Prepared / Checked /
-- Approved ...) of approval sheets. Empty = FULL_NAME. Lets a long name be written the way
-- QMS wants it on documents, e.g. "M. Rizky Pratama S.".
IF COL_LENGTH('dbo.TB_M_USER', 'DOCUMENT_NAME') IS NULL
    ALTER TABLE dbo.TB_M_USER ADD DOCUMENT_NAME VARCHAR(100) NULL;
GO

CREATE OR ALTER FUNCTION dbo.fn_User_DocumentName(@USERNAME VARCHAR(50))
RETURNS VARCHAR(255)
AS
BEGIN
    RETURN (SELECT COALESCE(NULLIF(LTRIM(RTRIM(DOCUMENT_NAME)), ''), FULL_NAME)
            FROM dbo.TB_M_USER WHERE USERNAME = @USERNAME);
END
GO
