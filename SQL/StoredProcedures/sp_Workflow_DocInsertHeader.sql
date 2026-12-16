SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
-- 2026-11-06: @DOCUMENT_ID (opsional) = alur khusus Document Category.
-- 2026-11-07: @IS_ACTIVE.
-- 2026-12-14 (WorkflowSimplify_Migration_20261214.sql): no creator level any more - one workflow
-- for every creator, step 1 is the creator. A workflow has a name and serves the categories saved
-- with sp_Workflow_DocSetCategories (none = the default of its level); that SP also checks that a
-- category / level default has one active workflow only. @CREATOR_LEVEL and @DOCUMENT_ID are
-- accepted but ignored, so an old caller does not fail.
CREATE OR ALTER PROCEDURE [dbo].[sp_Workflow_DocInsertHeader]
	@DOCUMENT_LEVEL		INT,
	@CREATOR_LEVEL 		INT = NULL,
	@LOGIN_USER				VARCHAR(255),
	@RETURN_MSG				VARCHAR(MAX) OUTPUT,
	@RETURN_ID				INT OUTPUT,
	@DOCUMENT_ID			INT = NULL,
	@IS_ACTIVE				BIT = 1,
	@WORKFLOW_NAME		VARCHAR(100) = NULL
AS
BEGIN TRY
	DECLARE @PROCESS_ID BIGINT,
					@LOCATION VARCHAR(255) = 'sp_Workflow_DocInsertHeader';

	EXEC sp_StartLog @PROCESS_ID OUTPUT, 'Workflow Document Header', 'Insert', @LOCATION, @LOGIN_USER

	SET @RETURN_ID = 0;
	SET @WORKFLOW_NAME = NULLIF(LTRIM(RTRIM(@WORKFLOW_NAME)), '');

	IF @DOCUMENT_LEVEL IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Document Level should not be empty.';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF @WORKFLOW_NAME IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Workflow Name should not be empty.';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	IF EXISTS (SELECT 1 FROM [dbo].[TB_M_WORKFLOW_DOC_H]
	           WHERE CREATOR_LEVEL IS NULL AND IS_ACTIVE = 1 AND WORKFLOW_NAME = @WORKFLOW_NAME AND @IS_ACTIVE = 1)
	BEGIN
		SET @RETURN_MSG = 'ERROR: An active workflow named "' + @WORKFLOW_NAME + '" already exists. Use another name.';
		EXEC sp_WriteLog @PROCESS_ID, '3', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
		RETURN 0;
	END

	INSERT INTO [dbo].[TB_M_WORKFLOW_DOC_H] (
		DOCUMENT_LEVEL,
		CREATOR_LEVEL,
		DOCUMENT_ID,
		WORKFLOW_NAME,
		IS_ACTIVE,
		CREATED_DT,
		CREATED_BY,
		CHANGED_DT,
		CHANGED_BY
	) VALUES (
		@DOCUMENT_LEVEL,
		NULL,
		NULL,
		@WORKFLOW_NAME,
		ISNULL(@IS_ACTIVE, 1),
		GETDATE(),
		@LOGIN_USER,
		GETDATE(),
		@LOGIN_USER
	)

	SET @RETURN_ID = SCOPE_IDENTITY();
	SET @RETURN_MSG = 'Successfully Save Data'
	EXEC sp_WriteLog @PROCESS_ID, '2', 'INF', @RETURN_MSG, @LOCATION, @LOGIN_USER
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	EXEC sp_WriteLog @PROCESS_ID, '4', 'ERR', @RETURN_MSG, @LOCATION, @LOGIN_USER
	SET @RETURN_ID = 0;
	RETURN 0;
END CATCH
GO
