using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// Document Numbering > Counters (P8, 2026-11-25). A counter is TB_M_SEQUENCE: the last number used
    /// per document prefix (ITD/SOP-INF-00), created by sp_GetNextSeqNo the first time a prefix is used.
    /// The list adds what the bare table lacks - the level and category of the prefix, its
    /// documents, the highest number they carry and the next number. A counter may be raised (Edit) or
    /// lowered (Reset), each with a reason, logged in TB_M_SEQUENCE_LOG
    /// (SQL/DocumentNumbering_P8_CounterLog_Migration.sql). Reset never goes below the highest number
    /// a document of the prefix already carries, so no number is given twice.
    /// </summary>
    public static class NumberCounterService
    {
        public class Counter
        {
            public string Type { get; set; }
            public string Code { get; set; }
            public int LastNo { get; set; }
            public string NextNumber { get; set; }
            public int? Level { get; set; }
            public string Category { get; set; }
            public int Documents { get; set; }
            /// <summary>The highest sequence a document of this prefix carries (Reset may not go below it).</summary>
            public int HighestUsed { get; set; }
            public DateTime? LastUsed { get; set; }
            public string ChangedBy { get; set; }
            public DateTime? ChangedDt { get; set; }
            public int Changes { get; set; }
            /// <summary>False for a document type that has no counter yet (it starts at 1 with its first document).</summary>
            public bool HasCounter { get; set; } = true;
            /// <summary>A key for the grid: the counter, or the level and type of one without a counter.</summary>
            public string RowKey => HasCounter ? "K|" + Type + "|" + Code : "C|" + Level + "|" + Category;
        }

        /// <summary>
        /// The rows of the Number grid (2026-12-16): every counter, plus a row for each active document type
        /// that has no counter yet, so its format can be changed before the first document is made.
        /// </summary>
        public static List<Counter> Rows(DBContext db)
        {
            var rows = List(db);
            var types = OrgChangeService.Query(db, @"SELECT [LEVEL] AS LV, DOCUMENT_CODE FROM dbo.TB_M_DOCUMENT
                WHERE ISNULL(DELETE_FLAG, 0) = 0 AND [LEVEL] BETWEEN 1 AND 4 ORDER BY [LEVEL], DOCUMENT_CODE");
            foreach (var t in types)
            {
                int level = Convert.ToInt32(t["LV"]);
                string category = t["DOCUMENT_CODE"] as string;
                if (rows.Any(c => c.HasCounter && c.Level == level && c.Category == category)) continue;
                rows.Add(new Counter { HasCounter = false, Level = level, Category = category, NextNumber = "-" });
            }
            return rows.OrderBy(c => c.Level ?? 9).ThenBy(c => c.Category).ThenBy(c => c.Code).ToList();
        }

        /// <summary>
        /// Deletes a counter that no document carries (current or history). The next document of that prefix
        /// starts at 1 again (sp_GetNextSeqNo makes the counter). Logged with its reason. Returns an error, or null.
        /// </summary>
        public static string Delete(DBContext db, string type, string code, string reason, string user)
        {
            reason = (reason ?? "").Trim();
            if (reason.Length < 5) return "Give the reason for the delete.";
            if (reason.Length > 500) reason = reason.Substring(0, 500);

            using var tx = db.Database.BeginTransaction();
            try
            {
                var row = OrgChangeService.Query(db, @"
                    SELECT ISNULL(Q.SEQ_NO, 0) AS SEQ_NO, A.DOCUMENTS
                    FROM dbo.TB_M_SEQUENCE Q WITH (UPDLOCK, HOLDLOCK)
                    OUTER APPLY (SELECT COUNT(DISTINCT P.DOCUMENT_CODE) AS DOCUMENTS FROM (" + PrefixDocs + @") P) A
                    WHERE Q.SEQ_TYPE = @T AND Q.SEQ_CODE = @C", ("@T", type), ("@C", code)).FirstOrDefault();
                if (row == null) { tx.Rollback(); return "Counter " + code + " not found."; }
                int documents = row["DOCUMENTS"] is int d ? d : 0;
                if (documents > 0)
                {
                    tx.Rollback();
                    return "Counter " + code + " cannot be deleted: " + documents + " document(s) carry its numbers. Use Set Number or Reset instead.";
                }
                OrgChangeService.Execute(db, @"
                    DELETE FROM dbo.TB_M_SEQUENCE WHERE SEQ_TYPE = @T AND SEQ_CODE = @C;
                    INSERT INTO dbo.TB_M_SEQUENCE_LOG (SEQ_TYPE, SEQ_CODE, ACTION, OLD_NO, NEW_NO, REASON, CHANGED_BY, CHANGED_DT)
                    VALUES (@T, @C, 'DELETE', @O, NULL, @R, @U, GETDATE());",
                    ("@T", type), ("@C", code), ("@O", Convert.ToInt32(row["SEQ_NO"])), ("@R", reason), ("@U", user));
                tx.Commit();
                return null;
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }

        // Documents of a counter, current revisions and history (a renumbered document keeps its old
        // number in history). The key (P9 number formats) is either the former prefix - the number is
        // prefix + '/' + digits - or holds a marker {#n} where the digits go ("HMMI/PDM/{#4}/2026").
        // K.L / K.R = the text before / after the digits; LEFT/RIGHT instead of LIKE: a key may hold '_' or '['.
        private const string PrefixDocs = @"
                SELECT X.DOCUMENT_CODE, X.LEVEL_CODE, X.DOCUMENT_ID, X.CREATED_DT,
                       TRY_CAST(SUBSTRING(X.DOCUMENT_CODE, LEN(K.L) + 1, LEN(X.DOCUMENT_CODE) - LEN(K.L) - LEN(K.R)) AS INT) AS SEQ
                FROM (SELECT DOCUMENT_CODE, LEVEL_CODE, DOCUMENT_ID, CREATED_DT FROM dbo.TB_R_DOCUMENT WHERE ISNULL(DELETE_FLAG, 0) = 0
                      UNION ALL
                      SELECT DOCUMENT_CODE, LEVEL_CODE, DOCUMENT_ID, CREATED_DT FROM dbo.TB_R_DOCUMENT_HISTORY) X
                CROSS APPLY (SELECT
                    CASE WHEN CHARINDEX('{#', Q.SEQ_CODE) > 0 THEN LEFT(Q.SEQ_CODE, CHARINDEX('{#', Q.SEQ_CODE) - 1) ELSE Q.SEQ_CODE + '/' END AS L,
                    CASE WHEN CHARINDEX('{#', Q.SEQ_CODE) > 0 THEN SUBSTRING(Q.SEQ_CODE, CHARINDEX('}', Q.SEQ_CODE, CHARINDEX('{#', Q.SEQ_CODE)) + 1, 100) ELSE '' END AS R) K
                WHERE LEFT(X.DOCUMENT_CODE, LEN(K.L)) = K.L
                  AND (K.R = '' OR RIGHT(X.DOCUMENT_CODE, LEN(K.R)) = K.R)
                  AND LEN(X.DOCUMENT_CODE) > LEN(K.L) + LEN(K.R)
                  AND SUBSTRING(X.DOCUMENT_CODE, LEN(K.L) + 1, LEN(X.DOCUMENT_CODE) - LEN(K.L) - LEN(K.R)) NOT LIKE '%[^0-9]%'";

        /// <summary>The number of a counter key and a sequence - as dbo.fn_NumberFormat_Compose.</summary>
        public static string Compose(string key, int seq)
        {
            var m = System.Text.RegularExpressions.Regex.Match(key ?? "", @"\{#(\d)\}");
            if (!m.Success) return key + "/" + seq.ToString().PadLeft(3, '0');
            return key.Substring(0, m.Index) + seq.ToString().PadLeft(int.Parse(m.Groups[1].Value), '0') + key.Substring(m.Index + m.Length);
        }

        public static List<Counter> List(DBContext db) =>
            OrgChangeService.Query(db, @"
                SELECT Q.SEQ_TYPE, Q.SEQ_CODE, ISNULL(Q.SEQ_NO, 0) AS SEQ_NO, ISNULL(Q.CHANGED_BY, Q.CREATED_BY) AS CHANGED_BY,
                       ISNULL(Q.CHANGED_DT, Q.CREATED_DT) AS CHANGED_DT,
                       A.DOCUMENTS, ISNULL(A.HIGHEST, 0) AS HIGHEST, A.LAST_USED,
                       L.LEVEL_CODE, C.DOCUMENT_CODE AS CATEGORY,
                       (SELECT COUNT(*) FROM dbo.TB_M_SEQUENCE_LOG G WHERE G.SEQ_TYPE = Q.SEQ_TYPE AND G.SEQ_CODE = Q.SEQ_CODE) AS CHANGES
                FROM dbo.TB_M_SEQUENCE Q
                OUTER APPLY (SELECT COUNT(DISTINCT P.DOCUMENT_CODE) AS DOCUMENTS, MAX(P.SEQ) AS HIGHEST, MAX(P.CREATED_DT) AS LAST_USED
                             FROM (" + PrefixDocs + @") P) A
                OUTER APPLY (SELECT TOP 1 P.LEVEL_CODE, P.DOCUMENT_ID FROM (" + PrefixDocs + @") P ORDER BY P.CREATED_DT DESC) L
                LEFT JOIN dbo.TB_M_DOCUMENT C ON C.DOCUMENT_ID = L.DOCUMENT_ID
                ORDER BY ISNULL(Q.CHANGED_DT, Q.CREATED_DT) DESC, Q.SEQ_CODE")
            .Select(r =>
            {
                string code = r["SEQ_CODE"] as string;
                int last = Convert.ToInt32(r["SEQ_NO"]);
                return new Counter
                {
                    Type = (r["SEQ_TYPE"] as string)?.Trim(),
                    Code = code,
                    LastNo = last,
                    NextNumber = Compose(code, last + 1),
                    // a prefix not used by a document yet shows no level
                    Level = r["LEVEL_CODE"] is int l ? l : (int?)null,
                    Category = r["CATEGORY"] as string,
                    Documents = r["DOCUMENTS"] is int d ? d : 0,
                    HighestUsed = r["HIGHEST"] is int h ? h : 0,
                    LastUsed = r["LAST_USED"] as DateTime?,
                    ChangedBy = r["CHANGED_BY"] as string,
                    ChangedDt = r["CHANGED_DT"] as DateTime?,
                    Changes = Convert.ToInt32(r["CHANGES"])
                };
            }).ToList();

        /// <summary>
        /// Sets a counter's last number. reset = false: may only go up; true: may go down, never below
        /// the highest number a document of the prefix carries. Returns an error, or null when saved.
        /// </summary>
        public static string Change(DBContext db, string type, string code, int newNo, string reason, bool reset, string user)
        {
            reason = (reason ?? "").Trim();
            if (reason.Length < 5) return "Give the reason for the change.";
            if (reason.Length > 500) reason = reason.Substring(0, 500);
            if (newNo < 0 || newNo > 99999) return "The number must be between 0 and 99999.";

            using var tx = db.Database.BeginTransaction();
            try
            {
                var row = OrgChangeService.Query(db, @"
                    SELECT ISNULL(Q.SEQ_NO, 0) AS SEQ_NO, ISNULL(A.HIGHEST, 0) AS HIGHEST
                    FROM dbo.TB_M_SEQUENCE Q WITH (UPDLOCK, HOLDLOCK)
                    OUTER APPLY (SELECT MAX(P.SEQ) AS HIGHEST FROM (" + PrefixDocs + @") P) A
                    WHERE Q.SEQ_TYPE = @T AND Q.SEQ_CODE = @C", ("@T", type), ("@C", code)).FirstOrDefault();
                if (row == null) { tx.Rollback(); return "Counter " + code + " not found."; }
                int current = Convert.ToInt32(row["SEQ_NO"]);
                int highest = row["HIGHEST"] is int h ? h : 0;

                if (newNo == current) { tx.Rollback(); return "Nothing changed: the last number is already " + current + "."; }
                if (!reset && newNo < current)
                { tx.Rollback(); return "Edit can only raise the number (now " + current + "). Use Reset to lower it."; }
                if (reset && newNo > current)
                { tx.Rollback(); return "Reset lowers the number (now " + current + "). Use Edit to raise it."; }
                if (newNo < highest)
                {
                    tx.Rollback();
                    return "The last number cannot be lower than " + highest + ": a document already carries " + Compose(code, highest)
                        + ", so the next number would be given twice.";
                }

                OrgChangeService.Execute(db, @"
                    UPDATE dbo.TB_M_SEQUENCE SET SEQ_NO = @N, CHANGED_BY = @U, CHANGED_DT = GETDATE() WHERE SEQ_TYPE = @T AND SEQ_CODE = @C;
                    INSERT INTO dbo.TB_M_SEQUENCE_LOG (SEQ_TYPE, SEQ_CODE, ACTION, OLD_NO, NEW_NO, REASON, CHANGED_BY, CHANGED_DT)
                    VALUES (@T, @C, @A, @O, @N, @R, @U, GETDATE());",
                    ("@T", type), ("@C", code), ("@N", newNo), ("@O", current), ("@A", reset ? "RESET" : "EDIT"), ("@R", reason), ("@U", user));
                tx.Commit();
                return null;
            }
            catch
            {
                tx.Rollback();
                throw;
            }
        }

        /// <summary>The changes of one counter, newest first.</summary>
        public static List<Dictionary<string, object>> Log(DBContext db, string type, string code) =>
            OrgChangeService.Query(db, @"SELECT G.LOG_ID, G.ACTION, G.OLD_NO, G.NEW_NO, G.REASON, G.CHANGED_DT,
                    ISNULL(U.FULL_NAME, G.CHANGED_BY) AS CHANGED_BY_NAME
                FROM dbo.TB_M_SEQUENCE_LOG G LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = G.CHANGED_BY
                WHERE G.SEQ_TYPE = @T AND G.SEQ_CODE = @C ORDER BY G.LOG_ID DESC", ("@T", type), ("@C", code));
    }
}
