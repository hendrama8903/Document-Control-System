-- READ_COMMITTED_SNAPSHOT (concurrency review, 2026-11-21)
--
-- Without it, a query that reads a row another user is changing WAITS until that user's
-- transaction ends. An approval holds its rows for the whole request (signature, status, e-mail
-- preparation, logs), so with many users the document grids, search and dashboards queue up behind
-- approvals and saves, and the waiting turns into "deadlock victim" errors. With it, a read gets the
-- last committed version of the row instead of waiting; writers still lock each other as before.
--
-- Safe for the check-then-act code fixed on 2026-11-21: those take explicit locks (UPDLOCK /
-- HOLDLOCK hints, sp_getapplock) or filter their UPDATE on the expected status, and locking hints
-- keep reading with locks under this setting.
--
-- Costs: row versions are kept in tempdb (watch tempdb size on the server); 14 bytes more per
-- changed row.
--
-- Run it when nobody is using the application: it needs the database to itself, and
-- WITH ROLLBACK IMMEDIATE disconnects every session (the application and Hangfire reconnect by
-- themselves, the request running at that moment fails once). Undo: the same with OFF.

USE [master];
GO

IF (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = 'DMS_NEW') = 0
BEGIN
	ALTER DATABASE [DMS_NEW] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
END
GO

SELECT name, is_read_committed_snapshot_on FROM sys.databases WHERE name = 'DMS_NEW';
GO
