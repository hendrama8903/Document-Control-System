-- =====================================================================
-- Perbaikan index Hangfire (go-live check 2026-12-01, request Hendra).
--
-- Masalah: DMS_NEW punya skema HangFire versi 9 (HangFire.[Schema]) tetapi hanya primary key-nya;
-- 9 index pendukung hilang (kemungkinan database pernah disalin tanpa index sekunder). Query
-- pembersih Hangfire (ExpirationManager) memakai index ExpireAt dan gagal dengan error 8622
-- "Query processor could not produce a query plan because of the hints" setiap aplikasi start,
-- sehingga riwayat job tidak pernah dibersihkan (per 2026-12-01: 2.380 job kedaluwarsa,
-- 26.914 baris HangFire.State, bertambah ~300 job/hari dari job index isi dokumen tiap 5 menit).
--
-- Definisi index di bawah = hasil Install.sql resmi Hangfire.SqlServer 1.8.6 (dipasang ke database
-- kosong lalu dibandingkan dengan DMS_NEW; 11 primary key sama persis, 9 index ini yang kurang).
-- Hanya menambah index; tidak mengubah data. Aman dijalankan ulang (IF NOT EXISTS).
-- Setelah index ada, Hangfire membersihkan riwayat lama dengan sendirinya saat aplikasi berjalan.
--
-- Jalankan di database DMS_NEW (dan di database hasil restore bila index-nya juga belum ada).
-- =====================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;   -- wajib untuk filtered index
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_HangFire_AggregatedCounter_ExpireAt' AND object_id = OBJECT_ID('HangFire.AggregatedCounter'))
    CREATE NONCLUSTERED INDEX [IX_HangFire_AggregatedCounter_ExpireAt] ON [HangFire].[AggregatedCounter] ([ExpireAt]) WHERE [ExpireAt] IS NOT NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_HangFire_Hash_ExpireAt' AND object_id = OBJECT_ID('HangFire.Hash'))
    CREATE NONCLUSTERED INDEX [IX_HangFire_Hash_ExpireAt] ON [HangFire].[Hash] ([ExpireAt]) WHERE [ExpireAt] IS NOT NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_HangFire_Job_ExpireAt' AND object_id = OBJECT_ID('HangFire.Job'))
    CREATE NONCLUSTERED INDEX [IX_HangFire_Job_ExpireAt] ON [HangFire].[Job] ([ExpireAt]) INCLUDE ([StateName]) WHERE [ExpireAt] IS NOT NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_HangFire_Job_StateName' AND object_id = OBJECT_ID('HangFire.Job'))
    CREATE NONCLUSTERED INDEX [IX_HangFire_Job_StateName] ON [HangFire].[Job] ([StateName]) WHERE [StateName] IS NOT NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_HangFire_List_ExpireAt' AND object_id = OBJECT_ID('HangFire.List'))
    CREATE NONCLUSTERED INDEX [IX_HangFire_List_ExpireAt] ON [HangFire].[List] ([ExpireAt]) WHERE [ExpireAt] IS NOT NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_HangFire_Server_LastHeartbeat' AND object_id = OBJECT_ID('HangFire.Server'))
    CREATE NONCLUSTERED INDEX [IX_HangFire_Server_LastHeartbeat] ON [HangFire].[Server] ([LastHeartbeat]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_HangFire_Set_ExpireAt' AND object_id = OBJECT_ID('HangFire.Set'))
    CREATE NONCLUSTERED INDEX [IX_HangFire_Set_ExpireAt] ON [HangFire].[Set] ([ExpireAt]) WHERE [ExpireAt] IS NOT NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_HangFire_Set_Score' AND object_id = OBJECT_ID('HangFire.Set'))
    CREATE NONCLUSTERED INDEX [IX_HangFire_Set_Score] ON [HangFire].[Set] ([Key], [Score]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_HangFire_State_CreatedAt' AND object_id = OBJECT_ID('HangFire.State'))
    CREATE NONCLUSTERED INDEX [IX_HangFire_State_CreatedAt] ON [HangFire].[State] ([CreatedAt] ASC);
GO

-- Cek: harus 20 index (11 primary key + 9 index di atas)
SELECT COUNT(*) AS hangfire_indexes
FROM sys.indexes i JOIN sys.tables t ON t.object_id = i.object_id
WHERE SCHEMA_NAME(t.schema_id) = 'HangFire' AND i.name IS NOT NULL;
GO
