SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaintenance_Insert]
		@DOCUMENT_TRANSACTION_ID int,
		@DOCUMENT_ID varchar(255),
		@DOCUMENT_CODE varchar(50),
		@DOCUMENT_TRANSACTION_NAME varchar(255),
		@DOCUMENT_TYPE varchar(50),
		@PROCESS_CODE varchar(50),
		@COMPANY_CODE varchar(50),
		--@DEPARTMENT_CODE varchar(50),
		@SECTION_CODE varchar(50),
		@ITEM_CHANGED varchar(255),
		@REASON varchar(255),
		@EXTERNAL_FLAG varchar(1),
		@REFERENCE_NO varchar(255),
		@SOURCE varchar(255),
		@DOCUMENT_DATE datetime,
		@FILE_PATH varchar(255),
		@STATUS varchar(1),
		@REVISION int,
		@APPROVAL_ID int,
		@DELETE_FLAG int,
		@DIVISION varchar(255),
		@CLASSIFIED varchar(255),
		@DEPARTMENT_ID int,
		@IMPACT_OTHER_FLAG CHAR(1),
		@LEVEL_CODE int,
		@CREATED_BY varchar(50),
		@CHANGED_BY varchar(50),
		@MENU_ID varchar(50),
		@DOCUMENT_CREATOR VARCHAR(50),
		@MANUAL_SEQ_NO INT = NULL,
		-- Fitur "Divisi Terkait" (SPR/SIPOCOR Level 2, request Hendra 2026-08-20) -
		-- daftar "KODE:ROLE" dipisah koma (mis. 'CED:MAIN_PIC,FAD:RELATED,
		-- ITD:NOTE_RELATED'), NULL/kosong kalau dokumen ini tidak pakai fitur
		-- Divisi Terkait. ROLE kosong/tanpa ':' dianggap 'RELATED' (default lama,
		-- backward compatible).
		@RELATED_DIVISIONS VARCHAR(MAX) = NULL,
		@RETURN_MSG VARCHAR(MAX) OUTPUT,
		@RETURN_ID	 		VARCHAR(MAX) OUTPUT,
		-- Ganti nomor saat revisi (Organization Change tahap 3, 2026-11-19): 1 = the revision gets a new
		-- number from the current owner department; the old number is kept in PREVIOUS_DOCUMENT_CODE.
		-- Last parameter, passed by name, so the positional call of the older parameters is unchanged.
		@RENUMBER BIT = 0,
		-- Management System (2026-11-19): QMS / K3L / ... of a new document; a revision keeps the
		-- system of the document it revises. Last parameter, by name.
		@MGMT_SYSTEM VARCHAR(10) = NULL,
		-- Management System P2 (2026-11-20): the parent document (PRO / SOP / IK / ACU) of a new
		-- document whose level the system numbers from a parent (K3L Level 4: HMMI/FR/K3L/PRO-001/001).
		-- Optional: without it the number is HMMI/FR/K3L/001. A revision keeps its parent. Last, by name.
		@PARENT_DOCUMENT_CODE VARCHAR(25) = NULL
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT
	, @LOCATION VARCHAR(255) = 'sp_DocumentMaintenance_Insert'
	, @rev_DOCUMENT_TRANSACTION_ID int
	, @rev_DOCUMENT_ID int
	, @rev_REVISION int
	, @rev_STEP int = 1
	, @rev_STATUS varchar(1)
	, @rev_PREVIOUS_CODE varchar(50)
	, @OLD_DOCUMENT_CODE varchar(50)
	, @SYS_CODE varchar(10)
	, @SYS_NUMBER varchar(10)
	, @SYS_ACTIVE bit
	, @SYS_PATTERN varchar(20)
	, @SYS_TEMPLATE varchar(200)
	, @rev_PARENT varchar(25)
	, @CREATE_DENIED varchar(500)

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Document Maintenance', 'Insert', @LOCATION, @CREATED_BY

	IF ISNULL(@DOCUMENT_TYPE, '') = '' OR ISNULL(@DOCUMENT_TYPE, 'null') = 'null'
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Type should not be null';
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	-- Management System (2026-11-19): a new document takes the chosen one (QMS when none), a
	-- revision the one of the document it revises. An archived system takes no new documents;
	-- when a system lists its creators, only they may create or revise its documents.
	IF @DOCUMENT_TYPE = '02'
		SELECT TOP 1 @SYS_CODE = MGMT_SYSTEM FROM TB_R_DOCUMENT
		WHERE DOCUMENT_CODE = @DOCUMENT_CODE AND ISNULL(DELETE_FLAG, 0) = 0 ORDER BY REVISION DESC, DOCUMENT_TRANSACTION_ID DESC;
	SET @SYS_CODE = ISNULL(NULLIF(@SYS_CODE, ''), ISNULL(NULLIF(@MGMT_SYSTEM, ''), 'QMS'));
	SELECT @SYS_NUMBER = NULLIF(NUMBER_CODE, ''), @SYS_ACTIVE = IS_ACTIVE FROM TB_M_MGMT_SYSTEM WHERE MGMT_SYSTEM_CODE = @SYS_CODE;
	-- how this system numbers this level (P2, 2026-11-20)
	SET @SYS_PATTERN = dbo.fn_MgmtSystem_NumberPattern(@SYS_CODE, @LEVEL_CODE);
	-- its template (P9, 2026-11-26): which parts the number needs ({PROCESS}, {PARENT}) comes from it
	SET @SYS_TEMPLATE = dbo.fn_NumberFormat_Template(@SYS_CODE, @LEVEL_CODE);
	IF @SYS_ACTIVE IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Unknown management system ' + @SYS_CODE;
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END
	IF @DOCUMENT_TYPE = '01' AND @SYS_ACTIVE = 0
	BEGIN
		SET @RETURN_MSG = 'ERROR: ' + @SYS_CODE + ' is archived and takes no new documents';
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END
	-- creating departments and named creators (P6, 2026-11-25)
	SET @CREATE_DENIED = dbo.fn_MgmtSystem_CreateDenied(@CREATED_BY, @SYS_CODE);
	IF @CREATE_DENIED IS NOT NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: ' + @CREATE_DENIED;
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

		IF @DOCUMENT_TYPE = '02'
		BEGIN
			IF @DOCUMENT_CODE IS NULL OR LEN(@DOCUMENT_CODE) < 1
			BEGIN
				SET @RETURN_MSG = 'ERROR: Document No should not be null';
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
		END

		IF @LEVEL_CODE IS NULL OR LEN(@LEVEL_CODE) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Document Level should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		-- Document Code (kategori TB_M_DOCUMENT) wajib: tanpa ini Type 01 lolos sampai
		-- sp_generate_doc_no -> sp_GetNextSeqNo dan gagal insert SEQ_CODE NULL (2026-11-04)
		IF @DOCUMENT_ID IS NULL OR LEN(@DOCUMENT_ID) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Document Code should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		IF @DOCUMENT_TRANSACTION_NAME IS NULL OR LEN(@DOCUMENT_TRANSACTION_NAME) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Document Name should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		IF @CLASSIFIED IS NULL OR LEN(@CLASSIFIED) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Classified Code should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		IF @COMPANY_CODE IS NULL OR LEN(@COMPANY_CODE) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Company Code should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		-- the process code is part of the number only where the format of this level uses it (QMS Level 2)
		IF CHARINDEX('{PROCESS}', ISNULL(@SYS_TEMPLATE, '')) > 0
		BEGIN
			IF @PROCESS_CODE IS NULL OR LEN(@PROCESS_CODE) < 1
			BEGIN
				SET @RETURN_MSG = 'ERROR: Process Code should not be null';
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
		END

		IF @DIVISION IS NULL OR LEN(@DIVISION) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Division Code should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		IF @DEPARTMENT_ID IS NULL OR LEN(@DEPARTMENT_ID) < 1
		BEGIN
			SET @RETURN_MSG = 'ERROR: Department Code should not be null';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		IF RIGHT(@DOCUMENT_CODE, 1) IN ('3', '4')
		BEGIN
			IF @SECTION_CODE IS NULL OR LEN(@SECTION_CODE) < 1
			BEGIN
				SET @RETURN_MSG = 'ERROR: Section should not be null';
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
		END

	IF @DOCUMENT_DATE IS NULL OR LEN(@DOCUMENT_DATE) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Date should not be null';
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	IF @DOCUMENT_CREATOR IS NULL OR LEN(@DOCUMENT_CREATOR) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Creator should not be null';
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	IF @FILE_PATH IS NULL OR LEN(@FILE_PATH) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Upload should not be null';
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	IF @DOCUMENT_TYPE = '02' --REVISION
	BEGIN
		-- Concurrency (2026-11-21): one revision of a document at a time. The "a revision is
		-- already pending" checks below read, then the INSERT much later writes; two users revising
		-- the same document at the same moment both passed them. Without a new number the unique
		-- index stopped the second with a raw SQL error; WITH a new number (@RENUMBER) both got
		-- different numbers and two pending revisions replaced the same document. The lock is held
		-- until DocumentMaintenanceController commits, so the second request waits, then sees the
		-- first one's pending revision and gets the normal message.
		IF @@TRANCOUNT = 0
		BEGIN
			SET @RETURN_MSG = 'ERROR: A revision must be saved inside a transaction.';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		DECLARE @revLock INT, @revLockResource NVARCHAR(255) = N'DOCUMENT_REVISION:' + @DOCUMENT_CODE;
		EXEC @revLock = sp_getapplock
			@Resource = @revLockResource,
			@LockMode = 'Exclusive',
			@LockOwner = 'Transaction',
			@LockTimeout = 30000;

		IF @revLock < 0
		BEGIN
			SET @RETURN_MSG = 'ERROR: Document ' + @DOCUMENT_CODE + ' is being revised by another user right now. Please try again.';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		-- The revision being revised is the one in force (Approved / Published), newest first; a
		-- correction of a revision rejected in P4D has the same revision number (2026-12-10). Before,
		-- this read every row without TOP 1, so the variables took the LAST row of the ordering - the
		-- lowest revision - and a revision rejected in approval was never the base either.
		SELECT TOP 1 @rev_DOCUMENT_TRANSACTION_ID = DOCUMENT_TRANSACTION_ID
			,@rev_DOCUMENT_ID = DOCUMENT_ID, @rev_REVISION = REVISION, @rev_STATUS = STATUS, @rev_PREVIOUS_CODE = PREVIOUS_DOCUMENT_CODE
			,@rev_PARENT = PARENT_DOCUMENT_CODE
		FROM TB_R_DOCUMENT
		WHERE DOCUMENT_CODE = @DOCUMENT_CODE AND ISNULL(DELETE_FLAG, 0) = 0
		ORDER BY CASE WHEN STATUS IN ('1', '5') THEN 0 ELSE 1 END, REVISION DESC, DOCUMENT_TRANSACTION_ID DESC

		-- Obsolete-control fix (Jul 2026): dokumen lama TIDAK lagi diarsipkan/dihapus di
		-- sini. Ia tetap current sampai revisi baru ini benar-benar disetujui
		-- (lihat sp_DocumentMaintenance_SupersedeRevision, dipanggil dari langkah
		-- approval terakhir). Guard di bawah mencegah dua draft revisi berjalan
		-- bersamaan untuk dokumen yang sama. (2026-12-10: checked on its own - the variable above
		-- never held the pending row, so this guard never fired and only the unique index stopped a
		-- second revision, with a raw SQL error.)
		IF EXISTS (SELECT 1 FROM TB_R_DOCUMENT WHERE DOCUMENT_CODE = @DOCUMENT_CODE
		           AND ISNULL(DELETE_FLAG, 0) = 0 AND STATUS = '0')
		BEGIN
			SET @RETURN_MSG = 'ERROR: A revision is already pending approval for this document';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		-- a pending revision that got a new number carries this number as its reference (2026-11-19)
		IF EXISTS (SELECT 1 FROM TB_R_DOCUMENT WHERE PREVIOUS_DOCUMENT_CODE = @DOCUMENT_CODE AND DOCUMENT_CODE <> @DOCUMENT_CODE
		           AND STATUS = '0' AND ISNULL(DELETE_FLAG, 0) = 0)
		BEGIN
			SET @RETURN_MSG = 'ERROR: A revision with a new number is already pending approval for this document';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END

		-- P4D-gated revision (Jul 2026, guard tetap - side effect pindah Aug 2026):
		-- a revision may only be started once the CURRENT revision of this document
		-- has been registered in P4D Maintenance (an active, non-deleted
		-- TB_R_CTRL_DOCUMENT row with OPERATION_TYPE = 1 - same definition of
		-- "registered" used by GetDocumentCodeLoginBased's NOT_EXIST_FLAG filter).
		-- CUMA DICEK di sini, TIDAK DIHAPUS - dokumen lama (rev sebelumnya) masih
		-- STATUS Approved/Published dan masih beredar resmi selama revisi ini masih
		-- Draft/pending approval, jadi registrasi P4D-nya harus tetap terlihat di
		-- grid P4D Maintenance selama itu (dulu baris ini langsung soft-delete di
		-- sini, bikin dokumen yang masih sah hilang dari P4D selama revisi pending -
		-- request Hendra 2026-08-16, ditemukan lewat pengujian). Retire registrasi
		-- P4D yang lama sekarang dipindah ke sp_DocumentMaintenance_SupersedeRevision,
		-- bareng saat dokumen lama benar-benar digantikan (revisi ini disetujui
		-- penuh) - bukan saat revisi BARU DIBUAT. Double-revision (2 draft revisi
		-- berjalan bersamaan) sudah dicegah terpisah oleh guard @rev_STATUS = '0'
		-- di atas, jadi tidak perlu soft-delete P4D untuk itu.
		IF NOT EXISTS (
			SELECT 1 FROM TB_R_CTRL_DOCUMENT ctrl
			WHERE ctrl.DOCUMENT_CODE = @DOCUMENT_CODE
			AND ISNULL(ctrl.DELETE_FLAG, 0) = 0
			AND ctrl.OPERATION_TYPE = 1
		)
		BEGIN
			SET @RETURN_MSG = 'ERROR: This document has not been registered in P4D Maintenance yet - register it in P4DMaintenance before creating a revision';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END
	END

	-- Revision number (2026-12-10, Hendra): it only goes up once QMS has accepted the current
	-- revision in P4D. When the registration of the current revision was rejected (and it was
	-- never accepted or sent), the corrected document keeps the same revision number; the rejected
	-- row moves to the history when the correction is approved (sp_DocumentMaintenance_SupersedeRevision).
	IF @DOCUMENT_TYPE = '02'
		AND EXISTS (SELECT 1 FROM TB_R_CTRL_DOCUMENT C WHERE C.DOCUMENT_TRANSACTION_ID = @rev_DOCUMENT_TRANSACTION_ID
		            AND ISNULL(C.DELETE_FLAG, 0) = 0 AND C.OPERATION_TYPE = 1 AND C.STATUS = '3')
		AND NOT EXISTS (SELECT 1 FROM TB_R_CTRL_DOCUMENT C WHERE C.DOCUMENT_TRANSACTION_ID = @rev_DOCUMENT_TRANSACTION_ID
		            AND ISNULL(C.DELETE_FLAG, 0) = 0 AND C.OPERATION_TYPE = 1 AND C.STATUS IN ('2', '5', '6'))
		SET @rev_STEP = 0;

	-- Ganti nomor saat revisi (2026-11-19, QMS): the revision gets a new number built from the
	-- current owner (department, section, category, process, company) like a new document; the
	-- old number becomes its reference. The revision number continues. Without @RENUMBER a
	-- revision keeps the number and carries the reference of an earlier change forward.
	IF @DOCUMENT_TYPE = '02'
	BEGIN
		SET @OLD_DOCUMENT_CODE = @rev_PREVIOUS_CODE;
		IF @RENUMBER = 1
		BEGIN
			DECLARE @rn_DEPARTMENT_CODE VARCHAR(50), @rn_DOC_CODE VARCHAR(50), @rn_NEW_CODE VARCHAR(25), @rn_MSG VARCHAR(500);
			SET @rn_DEPARTMENT_CODE = (SELECT DEPARTMENT_CODE FROM TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @DEPARTMENT_ID);
			SET @rn_DOC_CODE = (SELECT DOCUMENT_CODE FROM TB_M_DOCUMENT WHERE DOCUMENT_ID = ISNULL(@rev_DOCUMENT_ID, @DOCUMENT_ID));

			EXEC sp_generate_doc_no
				@LEVEL_CODE, @DIVISION, @rn_DEPARTMENT_CODE, @SECTION_CODE, @rn_DOC_CODE,
				@PROCESS_CODE, @COMPANY_CODE, @DOCUMENT_DATE, NULL,
				@rn_NEW_CODE OUTPUT, @rn_MSG OUTPUT, @pSystemCode = @SYS_NUMBER, @pMgmtSystem = @SYS_CODE,
				@pParentCode = @rev_PARENT;

			IF @rn_MSG IS NOT NULL OR @rn_NEW_CODE IS NULL
			BEGIN
				SET @RETURN_MSG = ISNULL(@rn_MSG, 'ERROR: The new document number could not be made');
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
			IF @rn_NEW_CODE = @DOCUMENT_CODE
			BEGIN
				SET @RETURN_MSG = 'ERROR: The new number would be the same as the current one; save the revision without changing the number';
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
			IF EXISTS (SELECT 1 FROM TB_R_DOCUMENT WHERE DOCUMENT_CODE = @rn_NEW_CODE AND ISNULL(DELETE_FLAG, 0) = 0)
			   OR EXISTS (SELECT 1 FROM TB_R_DOCUMENT_HISTORY WHERE DOCUMENT_CODE = @rn_NEW_CODE)
			BEGIN
				SET @RETURN_MSG = 'ERROR: The new number ' + @rn_NEW_CODE + ' is already used by another document. Check Document Numbering for this department';
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END

			SET @OLD_DOCUMENT_CODE = @DOCUMENT_CODE;
			SET @DOCUMENT_CODE = @rn_NEW_CODE;
		END
	END

	-- Parent document (P2, 2026-11-20): a revision keeps the parent of its document; a new document
	-- takes one only where its level is numbered from a parent, and it has to be a Level 2-3
	-- document of the same system with an approved / published revision, or a new one awaiting
	-- approval (dbo.fn_Document_IsParentable).
	IF @DOCUMENT_TYPE = '02'
		SET @PARENT_DOCUMENT_CODE = @rev_PARENT;
	ELSE IF CHARINDEX('{PARENT}', ISNULL(@SYS_TEMPLATE, '')) = 0
		SET @PARENT_DOCUMENT_CODE = NULL;
	ELSE IF NULLIF(@PARENT_DOCUMENT_CODE, '') IS NOT NULL
	BEGIN
		IF NOT EXISTS (
			SELECT 1 FROM TB_R_DOCUMENT P
			WHERE P.DOCUMENT_CODE = @PARENT_DOCUMENT_CODE AND ISNULL(P.DELETE_FLAG, 0) = 0
			  AND ISNULL(P.MGMT_SYSTEM, 'QMS') = @SYS_CODE AND P.LEVEL_CODE IN (2, 3)
			  AND dbo.fn_Document_IsParentable(P.DOCUMENT_CODE) = 1)
		BEGIN
			SET @RETURN_MSG = 'ERROR: The parent document ' + @PARENT_DOCUMENT_CODE + ' is not a current Level 2-3 document of ' + @SYS_CODE;
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END
	END
	ELSE
		SET @PARENT_DOCUMENT_CODE = NULL;

	-- P3 (2026-11-20): a new document takes a category of its own system (a revision keeps its category)
	IF @DOCUMENT_TYPE = '01' AND NOT EXISTS (SELECT 1 FROM TB_M_DOCUMENT WHERE DOCUMENT_ID = @DOCUMENT_ID AND MGMT_SYSTEM = @SYS_CODE)
	BEGIN
		SET @RETURN_MSG = 'ERROR: The Document Code (category) does not belong to ' + @SYS_CODE + '. Choose a category of this system.';
		SET @RETURN_ID = 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	IF @DOCUMENT_TYPE = '01' --IF NEW, GENERATE DOC NO
	BEGIN
			-- Updated By Arie (2023-08-24)
			DECLARE @DEPARTMENT_CODE VARCHAR(50), @DOC_CODE VARCHAR(50);
			SET @DEPARTMENT_CODE = (SELECT DEPARTMENT_CODE FROM TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @DEPARTMENT_ID);
			SET @DOC_CODE = (SELECT DOCUMENT_CODE FROM TB_M_DOCUMENT WHERE DOCUMENT_ID = @DOCUMENT_ID);
			SET @rev_DOCUMENT_ID = @DOCUMENT_ID

			DECLARE @genDocNoMsg VARCHAR(500);
			EXEC sp_generate_doc_no
				@LEVEL_CODE,
				@DIVISION,
				@DEPARTMENT_CODE,
				@SECTION_CODE,
				@DOC_CODE,
				@PROCESS_CODE,
				@COMPANY_CODE,
				@DOCUMENT_DATE,
				@MANUAL_SEQ_NO,
				@DOCUMENT_CODE OUTPUT,
				@genDocNoMsg OUTPUT,
				@pSystemCode = @SYS_NUMBER,  -- Management System number code (2026-11-19)
				@pMgmtSystem = @SYS_CODE,    -- its number pattern per level (P2, 2026-11-20)
				@pParentCode = @PARENT_DOCUMENT_CODE

			IF @genDocNoMsg IS NOT NULL
			BEGIN
				SET @RETURN_MSG = @genDocNoMsg;
				SET @RETURN_ID = 0;
				EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
				RETURN 0;
			END
	END

	-- Create Workflow Document
	DECLARE @RETVAL INT;
	-- @DOCUMENT_ID: alur khusus Document Category bila ada (2026-11-06).
	-- @rev_DOCUMENT_ID = kategori dokumen, terisi baik untuk dokumen baru maupun revisi.
	EXEC @RETVAL = sp_WorkflowDoc_Create @LEVEL_CODE, @CREATED_BY, NULL, @MENU_ID, @DOCUMENT_CREATOR, @RETURN_MSG OUTPUT, @APPROVAL_ID OUTPUT, @DOCUMENT_ID = @rev_DOCUMENT_ID,
		@DIVISION = @DIVISION, @DEPARTMENT_ID = @DEPARTMENT_ID, @SECTION_CODE = @SECTION_CODE  -- approvers of the owning department (2026-11-17)
	IF @RETVAL = 1
	BEGIN
		EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @CREATED_BY
	END
	ELSE BEGIN
	SET @RETURN_ID = 0;
	RETURN 0;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
		RETURN 0;
	END

	-- Divisi Terkait (SPR/SIPOCOR Level 2) - validasi tiap divisi terkait
	-- punya Div Head terdaftar (POSITION_ID=4), gagal cepat kalau tidak,
	-- SEBELUM dokumen jadi dibuat. TIDAK LAGI menambah langkah ke approval
	-- chain (TB_R_APPROVAL_D) - acknowledgment "Mengetahui" sekarang
	-- sepenuhnya terpisah, dilacak lewat kolom ACKNOWLEDGED_* di
	-- TB_R_DOCUMENT_RELATED_DIVISION sendiri (lihat
	-- sp_DocumentMaintenance_AcknowledgeRelatedDivision) - bukan bagian dari
	-- approval berjenjang biasa lagi (request Hendra 2026-08-20, koreksi
	-- desain sebelumnya yang menumpangkannya ke TB_R_APPROVAL_D).
	IF @RELATED_DIVISIONS IS NOT NULL AND LEN(@RELATED_DIVISIONS) > 0
	BEGIN
		DECLARE @missingDivision VARCHAR(10);

		-- "KODE:ROLE" -> ambil KODE saja (bagian sebelum ':') buat validasi Div
		-- Head - ROLE-nya tidak relevan di sini, semua role tetap perlu Div Head
		-- terdaftar.
		SELECT TOP 1 @missingDivision = LEFT(v, pos - 1)
		FROM (
			SELECT LTRIM(RTRIM(value)) AS v
			FROM STRING_SPLIT(@RELATED_DIVISIONS, ',')
			WHERE LEN(LTRIM(RTRIM(value))) > 0
		) trimmed
		CROSS APPLY (SELECT CHARINDEX(':', v + ':') AS pos) p
		WHERE NOT EXISTS (
				SELECT 1 FROM [dbo].[TB_M_USER_POS]
				WHERE POSITION_ID = 4 AND DIVISION = LEFT(v, pos - 1)
			);

		IF @missingDivision IS NOT NULL
		BEGIN
			SET @RETURN_MSG = 'ERROR: Div. Head belum terdaftar untuk divisi ' + @missingDivision + ' - tidak bisa menambahkan Divisi Terkait.';
			SET @RETURN_ID = 0;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
			RETURN 0;
		END
	END

	-- Snapshot nama Division/Department/Section (request Hendra 2026-08-22) -
	-- dibekukan SEKALI di sini saat record dibuat, supaya rename nama di
	-- Master Data tidak ikut mengubah tampilan dokumen yang sudah ada (lihat
	-- SQL/OrgMasterData_NameSnapshot_Migration.sql). Kode/ID tetap sumber
	-- kebenaran untuk relasi - kolom ini murni untuk display/print histori.
	DECLARE @snap_DIVISION_NAME VARCHAR(255), @snap_DEPARTMENT_CODE VARCHAR(5),
					@snap_DEPARTMENT_NAME VARCHAR(255), @snap_SECTION_NAME VARCHAR(255);

	SELECT @snap_DIVISION_NAME = DIV.DIVISION_NAME
	FROM [dbo].[TB_M_DIVISION] DIV WHERE DIV.DIVISION_CODE = @DIVISION;

	SELECT @snap_DEPARTMENT_CODE = DEP.DEPARTMENT_CODE, @snap_DEPARTMENT_NAME = DEP.DEPARTMENT_NAME
	FROM [dbo].[TB_M_DEPARTMENT] DEP WHERE DEP.DEPARTMENT_ID = @DEPARTMENT_ID;

	SELECT @snap_SECTION_NAME = SEC.SECTION_NAME
	FROM [dbo].[TB_M_SECTION] SEC WHERE SEC.SECTION_CODE = @SECTION_CODE AND SEC.DEPARTMENT_CODE = @snap_DEPARTMENT_CODE;

	INSERT INTO [dbo].[TB_R_DOCUMENT]
           ([DOCUMENT_CODE]
           ,[DOCUMENT_TRANSACTION_NAME]
           ,[DOCUMENT_TYPE]
           ,[PROCESS_CODE]
           ,[COMPANY_CODE]
           ,[SECTION_CODE]
           ,[SECTION_NAME]
           ,[ITEM_CHANGED]
           ,[REASON]
           ,[EXTERNAL_FLAG]
           ,[REFERENCE_NO]
           ,[SOURCE]
           ,[DOCUMENT_DATE]
           ,[FILE_PATH]
           ,[STATUS]
           ,[REVISION]
           ,[APPROVAL_ID]
           ,[LEVEL_CODE]
           ,[DOCUMENT_ID]
           ,[DELETE_FLAG]
           ,[CREATED_BY]
           ,[CREATED_DT]
           ,[CHANGED_BY]
           ,[CHANGED_DT]
		   ,DIVISION
		   ,DIVISION_NAME
		   ,CLASSIFIED
		   ,DEPARTMENT
		   ,DEPARTMENT_CODE
		   ,DEPARTMENT_NAME
			 ,IMPACT_OTHER_FLAG
			 ,DOCUMENT_CREATOR
			 ,PREVIOUS_DOCUMENT_CODE
			 ,MGMT_SYSTEM
			 ,PARENT_DOCUMENT_CODE)
     VALUES
           (@DOCUMENT_CODE
           ,@DOCUMENT_TRANSACTION_NAME
           ,@DOCUMENT_TYPE
           ,@PROCESS_CODE
           ,@COMPANY_CODE
           ,@SECTION_CODE
           ,@snap_SECTION_NAME
           ,@ITEM_CHANGED
           ,@REASON
           ,@EXTERNAL_FLAG
           ,@REFERENCE_NO
           ,@SOURCE
           ,@DOCUMENT_DATE
           ,@FILE_PATH
           ,0--@STATUS
           ,IIF(@DOCUMENT_TYPE = '02', @rev_REVISION + @rev_STEP, 0)
           ,@APPROVAL_ID
           ,@LEVEL_CODE
           ,@rev_DOCUMENT_ID
           ,0
           ,@CREATED_BY
           ,GETDATE()
           ,@CHANGED_BY
           ,GETDATE()
		   ,@DIVISION
		   ,@snap_DIVISION_NAME
		   ,@CLASSIFIED
		   ,@DEPARTMENT_ID
		   ,@snap_DEPARTMENT_CODE
		   ,@snap_DEPARTMENT_NAME
			 ,@IMPACT_OTHER_FLAG
			 ,@DOCUMENT_CREATOR
			 ,IIF(@DOCUMENT_TYPE = '02', @OLD_DOCUMENT_CODE, NULL)
			 ,@SYS_CODE
			 ,NULLIF(@PARENT_DOCUMENT_CODE, ''))

	DECLARE @curr_DOCUMENT_TRANSACTION_ID int
	SET @curr_DOCUMENT_TRANSACTION_ID = SCOPE_IDENTITY();

	IF @RELATED_DIVISIONS IS NOT NULL AND LEN(@RELATED_DIVISIONS) > 0
	BEGIN
		INSERT INTO [dbo].[TB_R_DOCUMENT_RELATED_DIVISION] (DOCUMENT_TRANSACTION_ID, DIVISION_CODE, DIVISION_NAME, DIVISION_ROLE, CREATED_BY, CREATED_DT)
		SELECT @curr_DOCUMENT_TRANSACTION_ID,
			   LEFT(v, pos - 1),
			   DIV.DIVISION_NAME,
			   ISNULL(NULLIF(LTRIM(RTRIM(SUBSTRING(v, pos + 1, 20))), ''), 'RELATED'),
			   @CREATED_BY, GETDATE()
		FROM (
			SELECT LTRIM(RTRIM(value)) AS v
			FROM STRING_SPLIT(@RELATED_DIVISIONS, ',')
			WHERE LEN(LTRIM(RTRIM(value))) > 0
		) trimmed
		CROSS APPLY (SELECT CHARINDEX(':', v + ':') AS pos) p
		LEFT JOIN [dbo].[TB_M_DIVISION] DIV ON DIV.DIVISION_CODE = LEFT(v, pos - 1);
	END

	IF @DOCUMENT_TYPE = '02' --REVISION
	BEGIN
		INSERT INTO [dbo].[TB_R_DOCUMENT_DISTRIBUTION]
           ([DOCUMENT_TRANSACTION_ID]
           ,[DEPARTMENT_ID]
           ,[DISTRIBUTION_DATE]
           ,[STATUS]
           ,[CREATED_BY]
           ,[CREATED_DT]
           ,[CHANGED_BY]
           ,[CHANGED_DT]
           ,[DIVISION]
           ,[DIVISION_NAME]
           ,[DEPARTMENT_CODE]
           ,[DEPARTMENT_NAME])
     SELECT
            @curr_DOCUMENT_TRANSACTION_ID
           ,DEPARTMENT_ID
           ,NULL
           ,0
           ,@CREATED_BY
           ,GETDATE()
           ,@CHANGED_BY
           ,GETDATE()
           ,DIVISION
           ,DIVISION_NAME
           ,DEPARTMENT_CODE
           ,DEPARTMENT_NAME
		FROM TB_R_DOCUMENT_DISTRIBUTION
		WHERE DOCUMENT_TRANSACTION_ID = @rev_DOCUMENT_TRANSACTION_ID

		-- Registrasi P4D dokumen lama SENGAJA TIDAK di-soft-delete di sini lagi -
		-- lihat komentar di guard P4D-gated revision di atas. Pindah ke
		-- sp_DocumentMaintenance_SupersedeRevision (request Hendra 2026-08-16).
	END

	-- Obsolete-control fix (Jul 2026): baris lama TIDAK dihapus di sini lagi.
	-- (dulu: DELETE FROM TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @rev_DOCUMENT_TRANSACTION_ID)
	-- Ia tetap ada & current sampai revisi baru ini disetujui penuh.

	UPDATE TB_R_APPROVAL_H
	SET TRANSACTION_ID = @curr_DOCUMENT_TRANSACTION_ID
	WHERE APPROVAL_ID = @APPROVAL_ID

	SET @RETURN_ID = @curr_DOCUMENT_TRANSACTION_ID
	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @CREATED_BY
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_ID = 0;
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @CREATED_BY
	RETURN 0;
END CATCH
GO
