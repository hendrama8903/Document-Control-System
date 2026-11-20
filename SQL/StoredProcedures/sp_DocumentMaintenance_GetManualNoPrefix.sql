-- Preview (read-only, tidak mengubah TB_M_SEQUENCE) untuk mode "Manual" di
-- form Add Document Preparation - membangun prefix nomor dokumen (mis.
-- "ITD/SOP-APP-02") persis dengan logika sp_generate_doc_no, supaya user
-- tahu format yang harus diikuti sebelum mengetik 3 digit angkanya sendiri.
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaintenance_GetManualNoPrefix]
	@LEVEL_CODE int,
	@DIVISION varchar(255),
	@DEPARTMENT_ID int,
	@SECTION_CODE varchar(50),
	@DOCUMENT_ID varchar(255),
	@PROCESS_CODE varchar(50),
	@COMPANY_CODE varchar(50),
	@DOCUMENT_DATE datetime,
	@MGMT_SYSTEM varchar(10) = NULL,          -- 2026-11-19: the document's management system
	@PARENT_DOCUMENT_CODE varchar(25) = NULL  -- P2 2026-11-20: parent of a Level 4 form (K3L)
AS
BEGIN
	-- P2 (2026-11-20): the same prefix as sp_generate_doc_no, from the system's pattern per level
	-- (dbo.fn_DocumentNumber_Prefix). NULL = a part the pattern needs is not filled in yet.
	DECLARE @DEPARTMENT_CODE VARCHAR(50), @DOC_CODE VARCHAR(50);

	SET @DEPARTMENT_CODE = (SELECT DEPARTMENT_CODE FROM TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @DEPARTMENT_ID);
	SET @DOC_CODE = (SELECT DOCUMENT_CODE FROM TB_M_DOCUMENT WHERE DOCUMENT_ID = @DOCUMENT_ID);

	SELECT dbo.fn_DocumentNumber_Prefix(@LEVEL_CODE, ISNULL(NULLIF(@MGMT_SYSTEM, ''), 'QMS'), @COMPANY_CODE, @DOC_CODE,
		@PROCESS_CODE, @DIVISION, @DEPARTMENT_CODE, @SECTION_CODE, @DOCUMENT_DATE, @PARENT_DOCUMENT_CODE) AS PREFIX;
END
GO
