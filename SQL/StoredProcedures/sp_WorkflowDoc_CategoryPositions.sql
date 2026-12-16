SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
-- Jabatan yang bisa muncul di approval chain sebuah Document Category - dipakai
-- pengecekan template di Document Category untuk memperingatkan kotak POS<id>
-- yang jabatannya tidak pernah ada di alur (kotak itu akan selalu kosong).
-- Request Hendra 2026-11-06 / 2026-11-07.
--
-- 2026-12-14 (WorkflowSimplify_Migration_20261214.sql): one workflow for every creator.
-- Any position can create a document (its box is filled by the creator), so every active
-- position is "in the flow"; NEEDS_BOX = the approver positions of the workflow (not the
-- creator's step). MAX_STEPS = the steps of the workflow, the creator's included, plus one
-- for a possible escalation step.
CREATE OR ALTER PROCEDURE [dbo].[sp_WorkflowDoc_CategoryPositions]
	@DOCUMENT_LEVEL INT,
	@DOCUMENT_ID		INT
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @WORKFLOW_DOC_ID INT;
	SELECT @WORKFLOW_DOC_ID = WORKFLOW_DOC_ID FROM dbo.fn_WorkflowDoc_FindHeader(@DOCUMENT_LEVEL, @DOCUMENT_ID, NULL);
	IF @WORKFLOW_DOC_ID IS NULL RETURN;

	SELECT
		P.POSITION_ID,
		P.POSITION_NAME,
		(SELECT COUNT(*) + 1 FROM dbo.TB_M_WORKFLOW_DOC_D D WHERE D.WORKFLOW_DOC_ID = @WORKFLOW_DOC_ID) AS MAX_STEPS,
		CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_M_WORKFLOW_DOC_D D
		                       WHERE D.WORKFLOW_DOC_ID = @WORKFLOW_DOC_ID AND D.IS_CREATOR = 0 AND D.POSITION_ID = P.POSITION_ID)
		          THEN 1 ELSE 0 END AS BIT) AS NEEDS_BOX
	FROM dbo.TB_M_POSITION P
	WHERE ISNULL(P.DELETE_FLAG, 0) = 0
	ORDER BY P.POSITION_ID;
END
GO
