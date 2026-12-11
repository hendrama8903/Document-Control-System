SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_P4DMaintenance_ApproveReject]
		@DOCUMENT_CTRL_ID int,
		@DOCUMENT_CODE varchar(50),
		@IS_APPROVED varchar(1),
		@REMARKS varchar(200),
		@LOGIN_USER varchar(50),
	@RETURN_MSG 				VARCHAR(MAX) OUTPUT

AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT
	, @LOCATION VARCHAR(255) = 'sp_P4DMaintenance_ApproveReject'
	, @rev_DOCUMENT_CTRL_ID int
	, @rev_REVISION int
	, @cur_STATUS char(1)
	, @cur_DOCUMENT_NO varchar(50)
					
	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'P4D Maintenance', 'ApproveReject', @LOCATION, @LOGIN_USER
	
	SELECT @cur_STATUS = [STATUS]
		, @cur_DOCUMENT_NO = DOCUMENT_CODE
	FROM TB_R_CTRL_DOCUMENT
	WHERE DOCUMENT_CTRL_ID = @DOCUMENT_CTRL_ID

	IF @IS_APPROVED = 'Y' OR @IS_APPROVED = 'N'
	BEGIN
		IF @cur_STATUS = '4'
		BEGIN
			SET @RETURN_MSG = 'ERROR: Document No ' + IIF(ISNULL(@DOCUMENT_CODE, '') = '', @cur_DOCUMENT_NO, @DOCUMENT_CODE) + ' is already deleted';
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
			RETURN 0;
		END
	END

	IF @IS_APPROVED = 'N'
	BEGIN
		IF @cur_STATUS <> '0'
		BEGIN
			SET @RETURN_MSG = 'ERROR: Document No ' + IIF(ISNULL(@DOCUMENT_CODE, '') = '', @cur_DOCUMENT_NO, @DOCUMENT_CODE) + ' is not in Draft status, reject is not allowed.';
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
			RETURN 0;
		END
	END

	-- Receive (Y) sekarang cuma langkah pertama: Draft -> On Progress.
	-- Sebelumnya langsung ke Received (2), tapi ditambah langkah Accept
	-- terpisah (sp_P4DMaintenance_Accept) yang baru benar-benar pindah ke
	-- Received - request user 2026-08-13.
	IF @IS_APPROVED = 'Y' AND @cur_STATUS <> '0'
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document No ' + IIF(ISNULL(@DOCUMENT_CODE, '') = '', @cur_DOCUMENT_NO, @DOCUMENT_CODE) + ' is not in Draft status, receive is not allowed';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	UPDATE TB_R_CTRL_DOCUMENT
	SET [STATUS] = IIF(@IS_APPROVED = 'Y', '1', '3')
		, [REMARKS] = IIF(@IS_APPROVED = 'Y', [REMARKS], @REMARKS)
		-- who rejected and when (2026-12-09); CHANGED_BY moves on with later edits such as Update Location
		, REJECTED_BY = IIF(@IS_APPROVED = 'Y', REJECTED_BY, @LOGIN_USER)
		, REJECTED_DT = IIF(@IS_APPROVED = 'Y', REJECTED_DT, GETDATE())
		, CHANGED_BY = @LOGIN_USER
		, CHANGED_DT = GETDATE()
	WHERE DOCUMENT_CTRL_ID = @DOCUMENT_CTRL_ID
		AND [STATUS] = '0'

	-- Concurrency (2026-11-21): the Draft check above and this update are two statements, so a
	-- Receive and a Reject (or two clicks) at the same moment both passed it and the last one won.
	-- Only the one that still finds it Draft changes it now; the other is told to refresh.
	IF @@ROWCOUNT = 0
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document No ' + IIF(ISNULL(@DOCUMENT_CODE, '') = '', @cur_DOCUMENT_NO, @DOCUMENT_CODE) + ' was just processed by another user. Please refresh.';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	SET @RETURN_MSG = 'Successfully '+ IIF(@IS_APPROVED = 'Y', 'Receive', 'Reject') +' Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 0;
END CATCH
GO
