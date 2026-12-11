-- 3) sp_DocumentHistory_Search - hasil dimap ke DocumentMaintenance juga
--    (DocumentMaintenanceRepo.SearchHistoryToMaintenance) - baris histori
--    lama, P4D_STATUS_VAL dikosongkan saja.
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentHistory_Search]
	@DOCUMENT_TRANSACTION_ID 	INT,
	@DOCUMENT_TRANSACTION_NAME  		VARCHAR(255),
	@DOCUMENT_CODE			VARCHAR(255),
	@DIVISION				  	VARCHAR(50),
	@DEPARTMENT_ID	  	INT,
	@DEPARTMENT_CODE  	VARCHAR(5),
	@PageNumber 				int,
	@PageSize 					int
AS
BEGIN

	DECLARE @QUERY VARCHAR(MAX)

	SET @QUERY = 'WITH data AS
								(
									SELECT
										ROW_NUMBER() OVER (ORDER BY S.DOCUMENT_TRANSACTION_ID DESC) as RowNumber,
										S.DOCUMENT_TRANSACTION_ID,
										S.DOCUMENT_CODE,
										S.DOCUMENT_TRANSACTION_NAME,
										S.CLASSIFIED,
										CLSYS.SYSTEM_VALUE AS CLASSIFIED_VAL,
										ISNULL(S.STATUS, ''0'') STATUS,
										-- a revision whose P4D registration QMS rejected never came into force (2026-12-10): shown as
										-- Rejected by QMS, not Obsolete, with the reason, who, when and the markups. STATUS stays 4.
										IIF(P4D.STATUS = ''3'', ''Rejected by QMS'', SYS.SYSTEM_VALUE) STATUS_DISPLAY,
										IIF(P4D.STATUS = ''3'', P4D.DOCUMENT_CTRL_ID, NULL) P4D_CTRL_ID,
										IIF(P4D.STATUS = ''3'', P4D.REMARKS, NULL) P4D_REJECT_REASON,
										IIF(P4D.STATUS = ''3'', COALESCE(RJ.FULL_NAME, P4D.REJECTED_BY, P4D.CHANGED_BY), NULL) P4D_REJECTED_BY,
										IIF(P4D.STATUS = ''3'', ISNULL(P4D.REJECTED_DT, P4D.CHANGED_DT), NULL) P4D_REJECTED_DT,
										IIF(P4D.STATUS = ''3'', (SELECT COUNT(*) FROM TB_R_P4D_MARKUP MK WHERE MK.DOCUMENT_CTRL_ID = P4D.DOCUMENT_CTRL_ID AND MK.DELETE_FLAG = 0), 0) P4D_MARKUP_COUNT,
										ISNULL(S.REVISION, 0) REVISION,
										ISNULL(S.ITEM_CHANGED, '''') ITEM_CHANGED,
										ISNULL(S.REASON, '''') REASON,
										ISNULL(S.REFERENCE_NO, '''') REFERENCE_NO,
										ISNULL(S.SOURCE, '''') SOURCE,
										S.CREATED_DT,
										S.CREATED_BY,
										S.CHANGED_DT,
										S.CHANGED_BY,
										'''' DISTRIBUTION,
										S.APPROVAL_ID APPROVAL_ID,
										S.DOCUMENT_TYPE DOCUMENT_TYPE,
										S.PROCESS_CODE PROCESS_CODE,
										S.COMPANY_CODE COMPANY_CODE,
										S.SECTION_CODE SECTION_CODE,
										ISNULL(S.SECTION_NAME, SEC.SECTION_NAME) SECTION_NAME,
										ISNULL(S.EXTERNAL_FLAG, '''') EXTERNAL_FLAG,
										CAST(S.DOCUMENT_DATE as date) DOCUMENT_DATE,
										ISNULL((SELECT MIN(HS.DOCUMENT_DATE) FROM TB_R_DOCUMENT_HISTORY HS WHERE HS.REVISION = 0 AND HS.DOCUMENT_CODE IN (SELECT LIN.CODE FROM dbo.fn_Document_CodeLineage(S.DOCUMENT_CODE) LIN)), S.DOCUMENT_DATE)  DOCUMENT_REVISION_0_DATE,
										ISNULL(S.FILE_PATH, '''') FILE_PATH,
										ISNULL(S.DEPARTMENT, 0) DEPARTMENT_ID,
										ISNULL(S.DEPARTMENT_CODE, D.DEPARTMENT_CODE) AS DEPARTMENT_CODE,
										ISNULL(S.DEPARTMENT_NAME, D.DEPARTMENT_NAME) AS DEPARTMENT_NAME,
										CAST(YEAR(S.DOCUMENT_DATE) as varchar(4)) DOCUMENT_YEAR,
										S.DIVISION DIVISION,
										ISNULL(S.DIVISION_NAME, DSYS.DIVISION_NAME) DIVISION_NAME,
										'''' IS_APPROVED,
										S.IMPACT_OTHER_FLAG,
										S.LEVEL_CODE,
										S.DOCUMENT_ID,
										S.DOCUMENT_CREATOR,
										0 AS DELETE_FLAG,
										DCAT.DOCUMENT_NAME,
										NULL NEXT_REVIEW_DATE, -- tidak relevan untuk dokumen obsolete, tapi WAJIB
										-- ada di result set (FromSqlRaw<DocumentMaintenance> butuh semua kolom
										-- ter-mapping, lihat DocumentMaintenanceRepo.SearchHistoryToMaintenance) -
										-- bug ditemukan 2026-08-16: tanpa ini, GeneratePengesahanPdf gagal
										-- (exception ketangkap) untuk dokumen obsolete, jatuh ke fallback Excel
										-- viewer biasa (bukan PDF, stempel OBSOLETE tidak sempat diterapkan).
										'''' CATEGORY_CODE,
										'''' P4D_STATUS_VAL,
										NULL CURRENT_APPROVAL_SEQ,
										NULL TOTAL_APPROVAL_SEQ,
										'''' CURRENT_APPROVAL_LABEL,
										'''' CURRENT_APPROVER,
										'''' CURRENT_APPROVER_NAME
									FROM [dbo].[TB_R_DOCUMENT_HISTORY] S
									-- the last registration of this revision, also when it was retired with the revision
									OUTER APPLY (SELECT TOP 1 C.DOCUMENT_CTRL_ID, C.STATUS, C.REMARKS, C.REJECTED_BY, C.REJECTED_DT, C.CHANGED_BY, C.CHANGED_DT
										FROM TB_R_CTRL_DOCUMENT C
										WHERE C.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID AND ISNULL(C.OPERATION_TYPE, 1) = 1 AND C.STATUS <> ''4''
										ORDER BY C.DOCUMENT_CTRL_ID DESC) P4D
									LEFT JOIN TB_M_USER RJ
										ON RJ.USERNAME = ISNULL(P4D.REJECTED_BY, P4D.CHANGED_BY)
									LEFT JOIN TB_M_DEPARTMENT D
										ON D.DEPARTMENT_ID = S.DEPARTMENT
									LEFT JOIN TB_M_SECTION SEC
										ON SEC.SECTION_CODE = S.SECTION_CODE AND SEC.DEPARTMENT_CODE = D.DEPARTMENT_CODE AND GETDATE() BETWEEN SEC.VALID_FROM AND SEC.VALID_TO AND SEC.DELETE_FLAG != 1
									LEFT JOIN TB_M_SYSTEM SYS
										on SYS.SYSTEM_TYPE = ''DOC_STATUS''
											AND SYS.SYSTEM_CODE = ISNULL(S.STATUS, ''0'')
									LEFT JOIN TB_M_SYSTEM CLSYS
										on CLSYS.SYSTEM_TYPE = ''CLASSIFIED''
											AND CLSYS.SYSTEM_CODE = ISNULL(S.CLASSIFIED, ''0'')
									LEFT JOIN TB_M_DIVISION DSYS
										on DSYS.DIVISION_CODE = ISNULL(S.DIVISION, ''0'')
									LEFT JOIN TB_M_DOCUMENT DCAT
										on DCAT.DOCUMENT_ID = S.DOCUMENT_ID
									WHERE 1 = 1 '

									IF ISNULL(@DIVISION, '') <> ''
									BEGIN
										SET @QUERY += ' AND D.DIVISION LIKE ''' + REPLACE(@DIVISION , '*', '%') + ''' '
										SET @QUERY += ' '
									END

									IF ISNULL(@DEPARTMENT_ID, '') <> ''
									BEGIN
										SET @QUERY += ' AND D.DEPARTMENT_ID LIKE ''' + REPLACE(@DEPARTMENT_ID , '*', '%') + ''' '
										SET @QUERY += ' '
									END

									IF ISNULL(@DEPARTMENT_CODE, '') <> ''
									BEGIN
										SET @QUERY += ' AND D.DEPARTMENT_CODE LIKE ''' + REPLACE(@DEPARTMENT_CODE , '*', '%') + ''' '
										SET @QUERY += ' '
									END

									IF ISNULL(@DOCUMENT_TRANSACTION_NAME, '') <> ''
									BEGIN
										SET @QUERY += ' AND S.DOCUMENT_TRANSACTION_NAME LIKE ''' + REPLACE(@DOCUMENT_TRANSACTION_NAME , '*', '%') + ''' '
									END

									IF ISNULL(@DOCUMENT_TRANSACTION_ID, '') <> '' --@DOCUMENT_NO IS NOT NULL
									BEGIN
										SET @QUERY += ' AND S.DOCUMENT_TRANSACTION_ID LIKE ''' + REPLACE(@DOCUMENT_TRANSACTION_ID , '*', '%') + ''' '
									END

									IF ISNULL(@DOCUMENT_CODE, '') <> '' --@DOCUMENT_NO IS NOT NULL
									BEGIN
										-- A document that got a new number at a revision (2026-11-19): its older
										-- revisions carry the old number, so an exact number lists the whole chain.
										IF CHARINDEX('*', @DOCUMENT_CODE) = 0
											SET @QUERY += ' AND S.DOCUMENT_CODE IN (SELECT LIN.CODE FROM dbo.fn_Document_CodeLineage(dbo.fn_Document_LatestCode('''
												+ REPLACE(@DOCUMENT_CODE, '''', '''''') + ''')) LIN) '
										ELSE
											SET @QUERY += ' AND S.DOCUMENT_CODE LIKE ''' + REPLACE(REPLACE(@DOCUMENT_CODE, '''', ''''''), '*', '%') + ''' '
									END

	SET @QUERY += '
								)
								SELECT * FROM data
								WHERE 1 = 1 '

	IF (@PageSize IS NOT NULL AND @PageNumber IS NOT NULL)
	BEGIN
		SET @QUERY += ' AND RowNumber > '+ CAST((@PageSize * (@PageNumber - 1)) AS VARCHAR) +' AND RowNumber <= ' +CAST(@PageSize + (@PageSize * (@PageNumber - 1)) AS VARCHAR);
	END

	EXEC(@QUERY)

END
GO
