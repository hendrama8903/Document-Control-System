SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_generate_doc_no]
  @pDocLevel AS varchar(10),
	@pDivCode AS varchar(10),
	@pDeptCode AS varchar(10),
	@pSectionCode AS varchar(10),
	@pDocCode AS varchar(10),
  @pProcessCode AS varchar(10),
  @pCompanyCode AS varchar(10),
	@pDate AS DATE,
	@pManualSeq AS INT = NULL,
	@pDocNo AS VARCHAR (25) OUTPUT,
	@pReturnMsg AS VARCHAR(500) OUTPUT,
	-- Management System (2026-11-19): its NUMBER_CODE (e.g. K3L) replaces the year (Level 1) and
	-- the process code (Level 2), e.g. HMMI/PRO/K3L/006. NULL = the QMS pattern. Last, by name.
	@pSystemCode AS VARCHAR(10) = NULL,
	-- Management System P2 (2026-11-20): the system code (QMS / K3L ...) - its pattern per level
	-- (TB_M_MGMT_SYSTEM.NUMBER_PATTERN_Ln, dbo.fn_DocumentNumber_Prefix) builds the prefix and
	-- @pSystemCode is then not used. @pParentCode: the parent document of a PARENT-pattern level
	-- (HMMI/FR/K3L/PRO-001/001). Both last, by name; without @pMgmtSystem the pattern before P2.
	@pMgmtSystem AS VARCHAR(10) = NULL,
	@pParentCode AS VARCHAR(50) = NULL

AS
BEGIN
	DECLARE @vDocNo VARCHAR(100);
	DECLARE @vYear NUMERIC;
	DECLARE @vSeq1 int ;
	DECLARE @vSeqType VARCHAR(50);

	Set @vSeqType = 'DOC_NO';
	set @vSeq1 = 0;
	SET @pReturnMsg = NULL;

	IF NULLIF(@pMgmtSystem, '') IS NOT NULL
	BEGIN
		SET @vDocNo = dbo.fn_DocumentNumber_Prefix(@pDocLevel, @pMgmtSystem, @pCompanyCode, @pDocCode, @pProcessCode,
			@pDivCode, @pDeptCode, @pSectionCode, @pDate, @pParentCode);
		IF @vDocNo IS NULL
		BEGIN
			SET @pReturnMsg = 'ERROR: The document number could not be made: a part its pattern needs is missing (category, process, department, section or parent document).';
			RETURN;
		END
	END
	ELSE
	-- Bangun prefix (belum termasuk 3 digit nomor urut) - persis pola lama, per level
	IF @pDocLevel = 1
	   BEGIN
	   SET @vYear = YEAR(@pDate);
		 SET @vDocNo = @pCompanyCode + '/' + @pDocCode + '/' + ISNULL(NULLIF(@pSystemCode, ''), CAST (@vYear as VARCHAR)) ;
		 END;
		ELSE
		IF @pDocLevel = 2
		   BEGIN
				 SET @vDocNo = @pCompanyCode + '/' + @pDocCode + '/' + ISNULL(NULLIF(@pSystemCode, ''), @pProcessCode)
			 END;
			 ELSE
		IF @pDocLevel = 4
		   BEGIN
			    SET @vDocNo = @pDivCode + '/'+  @pDocCode + '-' + @pDeptCode + '-' + @pSectionCode
			 END;
			 ELSE
			 IF @pDocLevel = 3
		   BEGIN
			    SET @vDocNo = @pDivCode + '/'+  @pDocCode + '-' + @pDeptCode + '-' + @pSectionCode
			 END;

	-- Number formats (P9, 2026-11-26): @vDocNo is now the counter KEY of the format - the text before
	-- "/001" for the former shape, or the number with its sequence marker ("HMMI/PDM/{#4}/2026") for
	-- another one. dbo.fn_NumberFormat_Compose puts the sequence in (padded, never cut).
	DECLARE @vKey VARCHAR(100) = @vDocNo;

	-- the number has to fit TB_R_DOCUMENT.DOCUMENT_CODE (25): never cut it short
	IF LEN(dbo.fn_NumberFormat_Compose(@vKey, 1)) > 25
	BEGIN
		SET @pReturnMsg = 'ERROR: The document number ' + dbo.fn_NumberFormat_Compose(@vKey, 1) + ' is longer than 25 characters. Use shorter codes or a shorter number format.';
		RETURN;
	END

	IF @pManualSeq IS NOT NULL
	BEGIN
		-- Manual (Jul 2026): user pilih sendiri nomor urutnya, mis. untuk
		-- mengisi nomor yang bolong karena draft lama dihapus. Wajib dicek
		-- belum dipakai dokumen aktif lain dengan prefix yang sama, lalu
		-- counter TB_M_SEQUENCE disamakan NAIK kalau nomor manual ini
		-- melebihi counter saat ini - supaya nomor "Generated" berikutnya
		-- untuk prefix yang sama tidak akan pernah tabrakan dengan nomor
		-- manual ini. Kalau nomor manual ini mengisi nomor bolong yang lebih
		-- kecil dari counter, counter TIDAK disentuh.
		IF @pManualSeq < 1 OR @pManualSeq > 99999
		BEGIN
			SET @pReturnMsg = 'ERROR: Manual document number must be between 1 and 99999.';
			RETURN;
		END

		SET @vDocNo = dbo.fn_NumberFormat_Compose(@vKey, @pManualSeq);
		IF LEN(@vDocNo) > 25
		BEGIN
			SET @pReturnMsg = 'ERROR: The document number ' + @vDocNo + ' is longer than 25 characters.';
			RETURN;
		END

		-- Concurrency guard (Aug 2026): without this, two callers requesting the same
		-- manual number at nearly the same time can both pass the "already in use"
		-- check below before either one has reserved it, and both go on to insert a
		-- live document with the identical DOCUMENT_CODE - reproduced and confirmed
		-- with a deliberately delayed test copy of this procedure (two concurrent
		-- sessions both got "ITD/SOP-APP-02/099" back with no error). sp_getapplock
		-- with @LockOwner='Transaction' ties the lock to the CALLER's transaction -
		-- sp_DocumentMaintenance_Insert always runs inside a transaction started by
		-- DocumentMaintenanceController, so the lock stays held through the actual
		-- INSERT INTO TB_R_DOCUMENT that happens later, back in the caller, not just
		-- for the duration of this procedure.
		IF @@TRANCOUNT = 0
		BEGIN
			SET @pReturnMsg = 'ERROR: Manual document numbering must run inside a transaction.';
			RETURN;
		END

		DECLARE @lockResult INT;
		EXEC @lockResult = sp_getapplock
			@Resource = @vDocNo,
			@LockMode = 'Exclusive',
			@LockOwner = 'Transaction',
			@LockTimeout = 10000;

		IF @lockResult < 0
		BEGIN
			SET @pReturnMsg = 'ERROR: Document number ' + @vDocNo + ' is currently being reserved by another request - please try again.';
			RETURN;
		END

		DECLARE @seqPrefix VARCHAR(100) = @vKey;
		DECLARE @curSeq INT;

		-- Concurrency (2026-11-21): lock the prefix's counter BEFORE the "already in use" check.
		-- An automatic number under the same prefix holds this row (sp_GetNextSeqNo, UPDLOCK +
		-- HOLDLOCK) until its document is committed, so a manual request for that same number now
		-- waits for it and then sees it in use, instead of checking too early and colliding with
		-- the unique index. The applock above only guarded manual against manual.
		SELECT @curSeq = SEQ_NO FROM TB_M_SEQUENCE WITH (UPDLOCK, HOLDLOCK)
		WHERE SEQ_TYPE = @vSeqType AND SEQ_CODE = @seqPrefix;

		IF EXISTS (
			SELECT 1 FROM TB_R_DOCUMENT
			WHERE DOCUMENT_CODE = @vDocNo AND ISNULL(DELETE_FLAG, 0) = 0
		)
		BEGIN
			SET @pReturnMsg = 'ERROR: Document number ' + @vDocNo + ' is already in use.';
			RETURN;
		END

		IF @curSeq IS NULL
		BEGIN
			INSERT INTO TB_M_SEQUENCE (SEQ_TYPE, SEQ_CODE, SEQ_NO, CREATED_BY, CREATED_DT, CHANGED_BY, CHANGED_DT)
			VALUES (@vSeqType, @seqPrefix, @pManualSeq, 'System', GETDATE(), 'System', GETDATE());
		END
		ELSE IF @pManualSeq > @curSeq
		BEGIN
			UPDATE TB_M_SEQUENCE
			SET SEQ_NO = @pManualSeq, CHANGED_BY = 'System', CHANGED_DT = GETDATE()
			WHERE SEQ_TYPE = @vSeqType AND SEQ_CODE = @seqPrefix;
		END

		SET @pDocNo = @vDocNo;
		RETURN;
	END

	-- Generated (Auto) - behavior lama, tidak berubah
	EXECUTE [dbo].[sp_GetNextSeqNo]
				 			 @SEQ_TYPE  = 'DOC_NO',
						 @SEQ_CODE  = @vKey,
	           @LOGIN_USER = 'System',
						 @p_seq_no = @vseq1 OUTPUT

	SET @vDocNo = dbo.fn_NumberFormat_Compose(@vKey, @vSeq1);
	IF LEN(@vDocNo) > 25
	BEGIN
		SET @pReturnMsg = 'ERROR: The document number ' + @vDocNo + ' is longer than 25 characters.';
		RETURN;
	END

	set @pDocNo = @vDocNo;
END
GO
