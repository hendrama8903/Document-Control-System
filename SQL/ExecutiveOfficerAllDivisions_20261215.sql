-- =====================================================================
-- Executive Officer without divisions = for all divisions (request Hendra 2026-12-15).
--
-- New User / Position: the Divisions of an Executive Officer (position 5) are optional now. An
-- EO saved without divisions has one TB_M_USER_POS row with DIVISION NULL and approves the EO
-- steps of every division - an EO saved for given divisions is still preferred for those.
-- Only position 5 may be saved without a division (sp_UserPosition_InsertUpdate).
--
-- Run this file, then SQL/StoredProcedures/sp_UserPosition_InsertUpdate.sql.
-- Supersedes fn_WorkflowDoc_PositionHolder of QmsOnly_Migration.sql.
-- =====================================================================
SET NOCOUNT ON;
GO

-- The holder of a position for a document: the creator where the step is theirs, else whoever
-- holds the position within its scope. DIVISION scope: a holder without a division (Executive
-- Officer for all divisions) counts for every division, after the holder of that division.
CREATE OR ALTER FUNCTION dbo.fn_WorkflowDoc_PositionHolder (
	@POSITION_ID INT, @FIRST_STEP BIT, @SAME_DEPT BIT,
	@C_USERNAME VARCHAR(50), @C_POSITION_ID INT, @C_POSITION_LEVEL INT, @C_DIVISION VARCHAR(50),
	@DIVISION VARCHAR(50), @DEPARTMENT_ID INT, @SECTION_ID INT)
RETURNS TABLE
AS
RETURN
	SELECT TOP 1 X.USERNAME
	FROM dbo.TB_M_POSITION P
	CROSS APPLY (
		-- The creator: the first step ("Dibuat", PIC) when the position has the creator's level;
		-- any step of their own position inside their own department (or company / own division scope).
		SELECT @C_USERNAME AS USERNAME, 0 AS ORD
		WHERE @C_USERNAME IS NOT NULL
		  AND ((@FIRST_STEP = 1 AND P.POSITION_LEVEL = @C_POSITION_LEVEL)
		       OR (@POSITION_ID = @C_POSITION_ID
		           AND (@SAME_DEPT = 1 OR @FIRST_STEP = 1 OR P.APPROVER_SCOPE = 'COMPANY'
		                OR (P.APPROVER_SCOPE = 'DIVISION' AND (@C_DIVISION = @DIVISION OR @C_DIVISION IS NULL)))))
		UNION ALL
		SELECT UP.USERNAME, CASE WHEN UP.DIVISION IS NULL THEN 2 ELSE 1 END AS ORD
		FROM dbo.TB_M_USER_POS UP
		WHERE UP.POSITION_ID = @POSITION_ID
		AND (
			P.APPROVER_SCOPE = 'COMPANY'
			OR (P.APPROVER_SCOPE = 'DIVISION'   AND (UP.DIVISION = @DIVISION OR UP.DIVISION IS NULL))
			OR (P.APPROVER_SCOPE = 'DEPARTMENT' AND UP.DIVISION = @DIVISION AND UP.DEPARTMENT_ID = @DEPARTMENT_ID)
			OR (P.APPROVER_SCOPE = 'SECTION'    AND UP.DIVISION = @DIVISION AND UP.DEPARTMENT_ID = @DEPARTMENT_ID
			    AND (UP.SECTION_ID = @SECTION_ID OR (@SECTION_ID IS NULL AND @SAME_DEPT = 0)))
		)
	) X
	WHERE P.POSITION_ID = @POSITION_ID
	ORDER BY X.ORD, X.USERNAME;
GO
