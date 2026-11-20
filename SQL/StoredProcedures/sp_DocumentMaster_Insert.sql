SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_DocumentMaster_Insert]
	@DOCUMENT_CODE 			VARCHAR(5),
	@DOCUMENT_NAME 			VARCHAR(255),
	@LEVEL 							INT,
	@FILE_PATH					VARCHAR(255),
	@REVIEW_CYCLE_MONTHS			INT = NULL,
	@LOGIN_USER 				VARCHAR(255),
	@RETURN_MSG 				VARCHAR(MAX) OUTPUT,
	-- Management System P3 (2026-11-20): the system the category belongs to. Last, by name.
	@MGMT_SYSTEM				VARCHAR(10) = 'QMS'
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT,
					@LOCATION VARCHAR(255) = 'sp_DocumentMaster_Insert';

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Document Master', 'Insert', @LOCATION, @LOGIN_USER

	IF @DOCUMENT_CODE IS NULL OR LEN(@DOCUMENT_CODE) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Code should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @DOCUMENT_NAME IS NULL OR LEN(@DOCUMENT_NAME) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Name should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @LEVEL IS NULL OR LEN(@LEVEL) < 1
	BEGIN
		SET @RETURN_MSG = 'ERROR: Level should not be null';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	-- FILE_PATH (attachment generik lama) sudah tidak wajib diisi lewat form ini -
	-- file master template pengesahan sekarang disimpan langsung ke
	-- wwwroot/document/Template/{CODE}.xls(x) oleh DocumentMasterController,
	-- terpisah dari kolom ini (request Hendra 2026-08-19).

	SET @MGMT_SYSTEM = ISNULL(NULLIF(@MGMT_SYSTEM, ''), 'QMS');
	IF NOT EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM WHERE MGMT_SYSTEM_CODE = @MGMT_SYSTEM)
	BEGIN
		SET @RETURN_MSG = 'ERROR: Unknown management system ' + @MGMT_SYSTEM;
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	-- a code is unique among the active categories of one system (P3): PRO may exist in QMS and K3L
	IF EXISTS (SELECT TOP 1 1 FROM [dbo].[TB_M_DOCUMENT]
 	WHERE [DOCUMENT_CODE] = @DOCUMENT_CODE AND MGMT_SYSTEM = @MGMT_SYSTEM
	AND [DELETE_FLAG] = 0)
	BEGIN
 			SET @RETURN_MSG = 'ERROR: ' + @MGMT_SYSTEM + ' already has an active Document Category with code ' + @DOCUMENT_CODE;
			EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
			RETURN 0;
 	END

	INSERT INTO [dbo].[TB_M_DOCUMENT] (
		DOCUMENT_CODE,
		DOCUMENT_NAME,
		[LEVEL],
		FILE_PATH,
		REVIEW_CYCLE_MONTHS,
		MGMT_SYSTEM,
		CREATED_DT,
		CREATED_BY,
		CHANGED_DT,
		CHANGED_BY
	) VALUES (
		@DOCUMENT_CODE,
		@DOCUMENT_NAME,
		@LEVEL,
		@FILE_PATH,
		@REVIEW_CYCLE_MONTHS,
		@MGMT_SYSTEM,
		GETDATE(),
		@LOGIN_USER,
		GETDATE(),
		@LOGIN_USER
	)

	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 0;
END CATCH
GO
