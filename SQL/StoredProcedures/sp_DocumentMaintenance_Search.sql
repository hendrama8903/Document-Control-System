-- =====================================================================
-- Tambah kolom P4D_STATUS_VAL ke entity DocumentMaintenance (TB_R_DOCUMENT)
-- supaya grid DocumentMaintenance/Index bisa menampilkan status dokumen
-- di P4D (Draft/On Progress/Received/Rejected/Sent/Partially Sent/Deleted)
-- tanpa harus buka menu P4D terpisah.
--
-- PENTING: model C# DocumentMaintenance.cs dipakai bareng (FromSqlRaw)
-- oleh BEBERAPA stored procedure berbeda, bukan cuma
-- sp_DocumentMaintenance_Search. EF Core FromSqlRaw<T> mewajibkan SEMUA
-- kolom yang di-map ke property T ada di hasil query, kalau tidak akan
-- error runtime "required column was not present" (lihat memory:
-- dms-fromsqlraw-column-parity-bug - job reminder dokumen pernah gagal
-- 129x gara-gara pola ini). Makanya di sini SEMUA SP yang dipetakan ke
-- DocumentMaintenance ikut ditambah kolom P4D_STATUS_VAL (isinya blank/
-- NULL kalau memang tidak relevan untuk SP tsb) - bukan cuma satu SP.
--
-- Jalankan di database DMS_NEW
-- =====================================================================

-- 1) sp_DocumentMaintenance_Search - grid utama DocumentMaintenance/Index.
--    Nilai P4D_STATUS_VAL = label status dari baris TB_R_CTRL_DOCUMENT
--    TERBARU (DOCUMENT_CTRL_ID terbesar) yang belum dihapus untuk
--    DOCUMENT_CODE tsb. Kosong ('') kalau belum pernah didaftarkan ke P4D.
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaintenance_Search]
	@DOCUMENT_TRANSACTION_ID 	INT,
	@DOCUMENT_CODE			VARCHAR(255),
	@DIVISION				  	VARCHAR(50),
	@DEPARTMENT_ID	  	INT,
	@DEPARTMENT_CODE  	VARCHAR(5),
	@DOCUMENT_TRANSACTION_NAME  		VARCHAR(255),
	@YEAR								VARCHAR(4),
	@STATUS							CHAR,
	@NOT_EXIST_FLAG 		char,
	@REVISION_ALLOWAL_FLAG	char,
	@EXCLUDE_MIGRATION_FLAG	char = NULL,
	@USERNAME			  		VARCHAR(255),
	@PageNumber 				int,
	@PageSize 					int
AS
BEGIN

	DECLARE @QUERY VARCHAR(MAX)
	DECLARE @DIVISION_COUNT INT
	DECLARE @DEPARTMENT_COUNT INT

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
										SYS.SYSTEM_VALUE STATUS_DISPLAY,
										ISNULL(S.REVISION, 0) REVISION,
						S.NEXT_REVIEW_DATE,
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
										ISNULL(S.DELETE_FLAG, 0) DELETE_FLAG,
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
										DCAT.DOCUMENT_NAME,
										DCAT.DOCUMENT_CODE AS CATEGORY_CODE,
										ISNULL((
											SELECT TOP 1 CSYS.SYSTEM_VALUE
											FROM TB_R_CTRL_DOCUMENT CTRL
											LEFT JOIN TB_M_SYSTEM CSYS
												ON CSYS.SYSTEM_TYPE = ''DOC_CTRL_STATUS'' AND CSYS.SYSTEM_CODE = CTRL.STATUS
											-- the registration of THIS revision (2026-12-09): matched by document number
											-- only, Rev. 1 waiting for approval showed the Rejected registration of Rev. 0.
											-- Old rows without a transaction id fall back to number + revision.
											WHERE (CTRL.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID
												OR (CTRL.DOCUMENT_TRANSACTION_ID IS NULL AND CTRL.DOCUMENT_CODE = S.DOCUMENT_CODE AND CTRL.REVISION = S.REVISION))
											AND ISNULL(CTRL.DELETE_FLAG, 0) = 0
											ORDER BY CTRL.DOCUMENT_CTRL_ID DESC
										), '''') P4D_STATUS_VAL,
										AH.CURRENT_SEQ AS CURRENT_APPROVAL_SEQ,
										(SELECT COUNT(*) FROM TB_R_APPROVAL_D ADT WHERE ADT.APPROVAL_ID = S.APPROVAL_ID) AS TOTAL_APPROVAL_SEQ,
										ISNULL(ADCUR.LABEL, '''') AS CURRENT_APPROVAL_LABEL,
										-- either-of-two step (P4, 2026-11-20): "user,alternate" and both names
										ISNULL(ADCUR.APPROVER, '''') + ISNULL('','' + ADCUR.ALT_APPROVER, '''') AS CURRENT_APPROVER,
										ISNULL(APPU.FULL_NAME, ISNULL(ADCUR.APPROVER, '''')) + ISNULL('' / '' + ALTU.FULL_NAME, '''') AS CURRENT_APPROVER_NAME
									FROM [dbo].[TB_R_DOCUMENT] S
									LEFT JOIN TB_M_DEPARTMENT D
										ON D.DEPARTMENT_ID = S.DEPARTMENT
									LEFT JOIN TB_M_SECTION SEC
										ON SEC.SECTION_CODE = S.SECTION_CODE AND SEC.DEPARTMENT_CODE = D.DEPARTMENT_CODE AND GETDATE() BETWEEN SEC.VALID_FROM AND SEC.VALID_TO AND SEC.DELETE_FLAG != 1
									LEFT JOIN TB_R_APPROVAL_H AH
										ON AH.APPROVAL_ID = S.APPROVAL_ID
									LEFT JOIN TB_R_APPROVAL_D ADCUR
										ON ADCUR.APPROVAL_ID = AH.APPROVAL_ID AND ADCUR.WORKFLOW_SEQ = AH.CURRENT_SEQ
									LEFT JOIN TB_M_USER APPU
										ON APPU.USERNAME = ADCUR.APPROVER
									LEFT JOIN TB_M_USER ALTU
										ON ALTU.USERNAME = ADCUR.ALT_APPROVER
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
									WHERE 1 = 1
									AND ISNULL(S.DELETE_FLAG, 0) = 0'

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
										-- an old number (before a renumbering revision, 2026-11-19) still finds the document
										SET @QUERY += ' AND (S.DOCUMENT_CODE LIKE ''' + REPLACE(REPLACE(@DOCUMENT_CODE, '''', ''''''), '*', '%') + ''''
											+ ' OR (S.PREVIOUS_DOCUMENT_CODE IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.fn_Document_CodeLineage(S.DOCUMENT_CODE) LIN'
											+ ' WHERE LIN.CODE LIKE ''' + REPLACE(REPLACE(@DOCUMENT_CODE, '''', ''''''), '*', '%') + '''))) '
									END

									IF ISNULL(@STATUS, '') <> '' --@DOCUMENT_NO IS NOT NULL
									BEGIN
										SET @QUERY += ' AND (S.STATUS LIKE ''' + REPLACE(@STATUS , '*', '%') + ''') '
									END

									IF ISNULL(@YEAR, '') <> ''  --@YEAR IS NOT NULL
										BEGIN
										SET @QUERY += ' AND YEAR(S.DOCUMENT_DATE) = ''' + REPLACE(@YEAR , '*', '') + ''' '
									END

									IF ISNULL(@USERNAME, '') <> ''  --@YEAR IS NOT NULL
										BEGIN
										SELECT @DIVISION_COUNT = COUNT(DIVISION) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;

										IF @DIVISION_COUNT > 0
										BEGIN
											-- Div Head Related Division (SPR/SIPOCOR Level 2) juga harus bisa
											-- menemukan dokumen ini di grid-nya sendiri supaya bisa Mengetahui -
											-- bukan cuma dokumen milik divisinya sendiri (request Hendra
											-- 2026-08-20, ditemukan saat testing: tanpa ini dokumen tidak
											-- pernah muncul untuk Div Head divisi terkait sama sekali).
											SET @QUERY += ' AND (
												S.DIVISION IN (SELECT DIVISION FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''')
												OR EXISTS (
													SELECT 1 FROM TB_R_DOCUMENT_RELATED_DIVISION RD
													WHERE RD.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID
													AND RD.DIVISION_CODE IN (SELECT DIVISION FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''' AND POSITION_ID = 4)
												)
											) '
										END
									END

									IF ISNULL(@USERNAME, '') <> ''  --@YEAR IS NOT NULL
										BEGIN
										SELECT @DEPARTMENT_COUNT = COUNT(DEPARTMENT_ID) FROM TB_M_USER_POS WHERE USERNAME = @USERNAME;

										IF @DEPARTMENT_COUNT > 0
										BEGIN
											SET @QUERY += ' AND S.DEPARTMENT IN (SELECT DEPARTMENT_ID FROM TB_M_USER_POS WHERE USERNAME = '''+ @USERNAME+''') '
										END
									END

										-- Dokumen hasil Legacy Document Import (SOURCE = 'MIGRATION') sudah
										-- jadi dokumen master (hardcopy sudah berstempel MASTER), bukan
										-- dokumen yang sedang disusun/diproses lewat Document Preparation -
										-- disembunyikan dari grid Index (request Hendra 2026-08-28). Cuma
										-- dipasang di action grid Search itu sendiri, bukan default SP -
										-- lookup lain (preview, download, approval, dst.) yang reuse SP ini
										-- lewat DocumentMaintenanceRepo.Search() harus tetap bisa menemukan
										-- dokumen migrasi.
										IF @EXCLUDE_MIGRATION_FLAG = '1'
										BEGIN
											SET @QUERY += ' AND ISNULL(S.SOURCE, '''') <> ''MIGRATION'' '
										END

										IF @NOT_EXIST_FLAG = '1'
										BEGIN
											SET @QUERY += ' AND NOT EXISTS (
															SELECT 1
															FROM TB_R_CTRL_DOCUMENT ctrl
															WHERE ctrl.DOCUMENT_CODE = S.DOCUMENT_CODE
															AND ctrl.DELETE_FLAG = ''0'' AND ctrl.OPERATION_TYPE = ''1''
														)';
										END

										IF @REVISION_ALLOWAL_FLAG = '1'
										BEGIN
											-- Phase (Jul 2026): Published (''5'') documents are current/effective too, same
											-- as Approved (''1'') - both are revisable. A revision may only be picked here
											-- once its P4D control entry reached a final QMS decision: Accepted (''2''),
											-- Rejected (''3''), or Sent / Partially Sent (''5'' / ''6''), which come after
											-- Accepted when QMS distributes the document. A document still Draft (''0'') or
											-- Checking (''1'') in P4D is not eligible, even though TB_R_DOCUMENT itself
											-- still shows Approved/Published. (2026-11-13: Sent / Partially Sent used to be
											-- left out, so no distributed document could be revised.)
											SET @QUERY += ' AND S.STATUS IN (''1'', ''5'') '
											SET @QUERY += ' AND EXISTS (
															SELECT 1
															FROM TB_R_CTRL_DOCUMENT ctrl
															WHERE ctrl.DOCUMENT_CODE = S.DOCUMENT_CODE
															AND ISNULL(ctrl.DELETE_FLAG, 0) = 0 AND ctrl.OPERATION_TYPE = 1
															AND ctrl.STATUS IN (2, 3, 5, 6)
														)';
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
