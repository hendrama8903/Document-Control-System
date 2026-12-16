SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
-- The categories a workflow serves (2026-12-14, WorkflowSimplify_Migration_20261214.sql).
-- @DOCUMENT_IDS: comma separated DOCUMENT_IDs; empty = the default workflow of its level
-- (used by the categories of that level without a workflow of their own).
-- An active workflow may not share a category with another active workflow, and a level has
-- one active default. Called after the header and steps are saved, in the same transaction.
-- @MOVE = 1 (the form, after the PIC confirmed): a category in another active workflow is moved
-- here; refused when that workflow would be left without any category (it would silently
-- become the default of its level).
CREATE OR ALTER PROCEDURE [dbo].[sp_Workflow_DocSetCategories]
	@WORKFLOW_DOC_ID	INT,
	@DOCUMENT_IDS			VARCHAR(MAX),
	@LOGIN_USER				VARCHAR(255),
	@RETURN_MSG				VARCHAR(MAX) OUTPUT,
	@MOVE							BIT = 0
AS
BEGIN TRY
	SET NOCOUNT ON;
	DECLARE @LEVEL INT, @ACTIVE BIT, @CONFLICT VARCHAR(MAX);

	SELECT @LEVEL = DOCUMENT_LEVEL, @ACTIVE = IS_ACTIVE
	FROM dbo.TB_M_WORKFLOW_DOC_H WHERE WORKFLOW_DOC_ID = @WORKFLOW_DOC_ID AND CREATOR_LEVEL IS NULL;

	IF @LEVEL IS NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: Workflow not found. It may have been deleted - refresh the page.';
		RETURN 0;
	END

	DECLARE @IDS TABLE (DOCUMENT_ID INT PRIMARY KEY);
	INSERT INTO @IDS (DOCUMENT_ID)
	SELECT DISTINCT TRY_CONVERT(INT, LTRIM(RTRIM(value)))
	FROM STRING_SPLIT(ISNULL(@DOCUMENT_IDS, ''), ',')
	WHERE LTRIM(RTRIM(value)) <> '' AND TRY_CONVERT(INT, LTRIM(RTRIM(value))) IS NOT NULL;   -- '' would convert to 0

	-- every category must exist and belong to the level of the workflow
	SELECT @CONFLICT = STRING_AGG(ISNULL(M.DOCUMENT_CODE, '#' + CAST(I.DOCUMENT_ID AS VARCHAR)), ', ')
	FROM @IDS I
	LEFT JOIN dbo.TB_M_DOCUMENT M ON M.DOCUMENT_ID = I.DOCUMENT_ID AND ISNULL(M.DELETE_FLAG, 0) <> 2
	WHERE M.DOCUMENT_ID IS NULL OR M.[LEVEL] <> @LEVEL;
	IF @CONFLICT IS NOT NULL
	BEGIN
		SET @RETURN_MSG = 'ERROR: These categories are not Level ' + CAST(@LEVEL AS VARCHAR) + ' categories: ' + @CONFLICT + '.';
		RETURN 0;
	END

	IF @ACTIVE = 1
	BEGIN
		-- a category in another active workflow
		SELECT @CONFLICT = STRING_AGG(M.DOCUMENT_CODE + ' (' + ISNULL(H.WORKFLOW_NAME, '#' + CAST(H.WORKFLOW_DOC_ID AS VARCHAR)) + ')', ', ')
		FROM @IDS I
		JOIN dbo.TB_M_WORKFLOW_DOC_CATEGORY K ON K.DOCUMENT_ID = I.DOCUMENT_ID
		JOIN dbo.TB_M_WORKFLOW_DOC_H H ON H.WORKFLOW_DOC_ID = K.WORKFLOW_DOC_ID
		JOIN dbo.TB_M_DOCUMENT M ON M.DOCUMENT_ID = I.DOCUMENT_ID
		WHERE H.IS_ACTIVE = 1 AND H.CREATOR_LEVEL IS NULL AND H.WORKFLOW_DOC_ID <> @WORKFLOW_DOC_ID;
		IF @CONFLICT IS NOT NULL AND ISNULL(@MOVE, 0) = 0
		BEGIN
			SET @RETURN_MSG = 'ERROR: These categories already have an active workflow: ' + @CONFLICT
				+ '. Remove them there first, or deactivate that workflow.';
			RETURN 0;
		END

		IF @CONFLICT IS NOT NULL
		BEGIN
			-- a workflow that would lose all its categories
			SELECT @CONFLICT = STRING_AGG(ISNULL(H.WORKFLOW_NAME, '#' + CAST(H.WORKFLOW_DOC_ID AS VARCHAR)), ', ')
			FROM dbo.TB_M_WORKFLOW_DOC_H H
			WHERE H.IS_ACTIVE = 1 AND H.CREATOR_LEVEL IS NULL AND H.WORKFLOW_DOC_ID <> @WORKFLOW_DOC_ID
			AND EXISTS (SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_CATEGORY K WHERE K.WORKFLOW_DOC_ID = H.WORKFLOW_DOC_ID)
			AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_CATEGORY K
			                WHERE K.WORKFLOW_DOC_ID = H.WORKFLOW_DOC_ID AND K.DOCUMENT_ID NOT IN (SELECT DOCUMENT_ID FROM @IDS));
			IF @CONFLICT IS NOT NULL
			BEGIN
				SET @RETURN_MSG = 'ERROR: Workflow "' + @CONFLICT + '" would be left without any category. Deactivate or edit it first, or leave one of its categories there.';
				RETURN 0;
			END

			DELETE K
			FROM dbo.TB_M_WORKFLOW_DOC_CATEGORY K
			JOIN dbo.TB_M_WORKFLOW_DOC_H H ON H.WORKFLOW_DOC_ID = K.WORKFLOW_DOC_ID
			WHERE K.DOCUMENT_ID IN (SELECT DOCUMENT_ID FROM @IDS)
			AND H.IS_ACTIVE = 1 AND H.CREATOR_LEVEL IS NULL AND H.WORKFLOW_DOC_ID <> @WORKFLOW_DOC_ID;
		END

		-- a second active default of the level
		IF NOT EXISTS (SELECT 1 FROM @IDS)
		BEGIN
			SELECT TOP 1 @CONFLICT = ISNULL(H.WORKFLOW_NAME, '#' + CAST(H.WORKFLOW_DOC_ID AS VARCHAR))
			FROM dbo.TB_M_WORKFLOW_DOC_H H
			WHERE H.IS_ACTIVE = 1 AND H.CREATOR_LEVEL IS NULL AND H.DOCUMENT_LEVEL = @LEVEL AND H.WORKFLOW_DOC_ID <> @WORKFLOW_DOC_ID
			AND NOT EXISTS (SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_CATEGORY K WHERE K.WORKFLOW_DOC_ID = H.WORKFLOW_DOC_ID);
			IF @CONFLICT IS NOT NULL
			BEGIN
				SET @RETURN_MSG = 'ERROR: Level ' + CAST(@LEVEL AS VARCHAR) + ' already has an active default workflow ("' + @CONFLICT
					+ '"). Choose the categories this workflow is for, or deactivate the other one first.';
				RETURN 0;
			END
		END
	END

	DELETE FROM dbo.TB_M_WORKFLOW_DOC_CATEGORY WHERE WORKFLOW_DOC_ID = @WORKFLOW_DOC_ID;
	INSERT INTO dbo.TB_M_WORKFLOW_DOC_CATEGORY (WORKFLOW_DOC_ID, DOCUMENT_ID)
	SELECT @WORKFLOW_DOC_ID, DOCUMENT_ID FROM @IDS;

	SET @RETURN_MSG = 'Successfully Save Data';
	RETURN 1;
END TRY
BEGIN CATCH
	SET @RETURN_MSG = 'ERROR: ' + ERROR_PROCEDURE() +': '+ ERROR_MESSAGE() + ', at line = ' +  CAST(ERROR_LINE() AS VARCHAR);
	RETURN 0;
END CATCH
GO
