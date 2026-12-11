SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_Approval_Approve]
	@APPROVAL_ID		INT,
	@WORKFLOW_SEQ 	INT,
	@APPROVER 			VARCHAR(50),
	@REMARK					VARCHAR(255),
	@LOGIN_USER 		VARCHAR(255),
	@RETURN_MSG 		VARCHAR(MAX) OUTPUT
AS
BEGIN TRY
	SET NOCOUNT ON;

	-- Concurrency (2026-11-21): lock the approval header first. Every approve, reject and reassign
	-- of this approval takes this lock (UPDLOCK + HOLDLOCK, kept until the caller's transaction
	-- ends), so two clicks, or the approver and the alternate at the same moment, are handled one
	-- after the other and the second sees the result of the first. Before, both passed the
	-- "still pending" check below and both went through (double signature and e-mail; an approve
	-- and a reject together left the header and the steps disagreeing). The step must also be the
	-- one the approval is waiting on and the approval still in progress: a stale page could act on
	-- a later step, or on a step of an approval that was already rejected.
	DECLARE @H_STATUS CHAR(1), @H_SEQ INT;
	SELECT @H_STATUS = [APPROVAL_STATUS], @H_SEQ = [CURRENT_SEQ]
	FROM [dbo].[TB_R_APPROVAL_H] WITH (UPDLOCK, HOLDLOCK)
	WHERE [APPROVAL_ID] = @APPROVAL_ID;

	IF @H_STATUS IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Approval data not found.';
		RETURN 0;
	END

	IF @H_STATUS <> '0' OR ISNULL(@H_SEQ, -1) <> @WORKFLOW_SEQ
	BEGIN
		SET @RETURN_MSG = 'ERROR: This approval step is no longer waiting for action - it may already be done by another user. Please refresh.';
		RETURN 0;
	END

	-- Either-of-two step (Management System P4, 2026-11-20): the alternate may act instead; the two
	-- swap first, so the step carries who actually approved (signature, print, history).
	UPDATE [dbo].[TB_R_APPROVAL_D]
		SET [ALT_APPROVER] = [APPROVER], [APPROVER] = @APPROVER
	WHERE [APPROVAL_ID] = @APPROVAL_ID
		AND [WORKFLOW_SEQ] = @WORKFLOW_SEQ
		AND [ALT_APPROVER] = @APPROVER
		AND [STATUS] = '0';

	-- only the approver (or alternate) of this pending step may act on it (2026-11-20): before, a
	-- call from anyone else changed no step but still moved the approval on
	IF NOT EXISTS (SELECT 1 FROM [dbo].[TB_R_APPROVAL_D]
	               WHERE [APPROVAL_ID] = @APPROVAL_ID AND [WORKFLOW_SEQ] = @WORKFLOW_SEQ
	                 AND [APPROVER] = @APPROVER AND [STATUS] = '0')
	BEGIN
		SET @RETURN_MSG = 'ERROR: This approval step is not waiting for ' + ISNULL(@APPROVER, '(empty)') + ' - it may already be done.';
		RETURN 0;
	END

	UPDATE [dbo].[TB_R_APPROVAL_D]
		SET [STATUS] = 1,
				[REMARK] = @REMARK,
				[CHANGED_BY] = @LOGIN_USER,
				[CHANGED_DT] = GETDATE()
	WHERE [APPROVAL_ID] = @APPROVAL_ID
		AND	[WORKFLOW_SEQ] = @WORKFLOW_SEQ
		AND	[APPROVER] = @APPROVER
		AND	[STATUS] = '0'

	IF @@ROWCOUNT = 0
	BEGIN
		SET @RETURN_MSG = 'ERROR: This approval step was just processed by another user. Please refresh.';
		RETURN 0;
	END

	-- Check If Last Seq
	DECLARE @MAX_SEQ INT
	SELECT @MAX_SEQ = MAX(WORKFLOW_SEQ) FROM [dbo].[TB_R_APPROVAL_D] WHERE [APPROVAL_ID] = @APPROVAL_ID

	IF (@WORKFLOW_SEQ = @MAX_SEQ)
	BEGIN
		UPDATE [dbo].[TB_R_APPROVAL_H]
			SET [APPROVAL_STATUS] = 1,
					[CHANGED_BY] = @LOGIN_USER,
					[CHANGED_DT] = GETDATE()
		WHERE [APPROVAL_ID] = @APPROVAL_ID
	END
	ELSE BEGIN
		-- Lanjut ke seq berikutnya yang benar-benar ada
		-- (urutan bisa melompat kalau ada langkah yang dilewati,
		--  mis. section tanpa Section Head)
		DECLARE @NEXT_SEQ INT
		SELECT @NEXT_SEQ = MIN(WORKFLOW_SEQ)
		FROM [dbo].[TB_R_APPROVAL_D]
		WHERE [APPROVAL_ID] = @APPROVAL_ID AND [WORKFLOW_SEQ] > @WORKFLOW_SEQ

		UPDATE [dbo].[TB_R_APPROVAL_H]
			SET [CURRENT_SEQ] = @NEXT_SEQ,
					[CHANGED_BY] = @LOGIN_USER,
					[CHANGED_DT] = GETDATE()
		WHERE [APPROVAL_ID] = @APPROVAL_ID
	END

	SET @RETURN_MSG = 'Successfully Approve Data'
	RETURN 1;

END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	RETURN 0;
END CATCH
GO
