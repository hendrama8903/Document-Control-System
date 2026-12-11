SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE OR ALTER PROCEDURE [dbo].[sp_GetNextSeqNo]
	@SEQ_TYPE  	VARCHAR(50),
	@SEQ_CODE  	VARCHAR(50),
	@LOGIN_USER VARCHAR(255),
	@p_seq_no   INT OUTPUT
AS
BEGIN
	SET NOCOUNT ON;

	-- Concurrency (2026-11-21): this used to SELECT the counter and UPDATE it to +1 as two
	-- statements without a lock, so two users numbering under the same prefix at the same moment
	-- could both read the same SEQ_NO and get the same number (the unique index on
	-- TB_R_DOCUMENT then threw a raw SQL error at the second one), and two first-time callers of a
	-- new prefix both INSERTed and hit the primary key. Now the increment is one atomic UPDATE
	-- that also reads the new value, under UPDLOCK + HOLDLOCK: the row - or, for a prefix that has
	-- no row yet, the key range where it would go - stays locked until the transaction ends, so
	-- the next caller waits and then reads the number after it. The procedure's own transaction
	-- makes this hold when it is called without one; inside the caller's transaction (document
	-- insert, submission, copy request) the lock lasts until that commits, so a rolled-back
	-- document gives its number back instead of leaving a gap behind another one.
	DECLARE @SEQ_NO INT;

	BEGIN TRANSACTION;

	UPDATE TB_M_SEQUENCE WITH (UPDLOCK, HOLDLOCK)
	SET @SEQ_NO = SEQ_NO = SEQ_NO + 1,
		CHANGED_BY = @LOGIN_USER,
		CHANGED_DT = GETDATE()
	WHERE SEQ_TYPE = @SEQ_TYPE
	AND SEQ_CODE = @SEQ_CODE;

	IF @@ROWCOUNT = 0
	BEGIN
		INSERT INTO TB_M_SEQUENCE (
			SEQ_TYPE,
			SEQ_CODE,
			SEQ_NO,
			CREATED_BY,
			CREATED_DT,
			CHANGED_BY,
			CHANGED_DT
		) VALUES (
			@SEQ_TYPE,
			@SEQ_CODE,
			1,
			@LOGIN_USER,
			GETDATE(),
			@LOGIN_USER,
			GETDATE()
		);
		SET @SEQ_NO = 1;
	END

	COMMIT TRANSACTION;

	SET @p_seq_no = @SEQ_NO;
END
GO
