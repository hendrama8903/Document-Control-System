using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// The number format of each document level (Document Numbering > Number Format): TB_M_NUMBER_LEVEL
    /// holds the TB_M_NUMBER_FORMAT code of Level 1-4, TB_M_NUMBER_LEVEL_LOG every change with its reason
    /// and effective date. Until 2026-12-11 this was kept per management system; the DMS now has QMS only
    /// (SQL/QmsOnly_Migration.sql). Also the report of renumbered documents (Number Mapping).
    /// </summary>
    public static class NumberLevelService
    {
        public class LevelFormats
        {
            /// <summary>Number format of Level 1-4 (index 0-3), defaults and due changes included.</summary>
            public string[] Formats { get; set; }
            /// <summary>The template of each level's format, e.g. {COMPANY}/{CATEGORY}/{YEAR}/{SEQ:3}.</summary>
            public string[] Templates { get; set; }
            /// <summary>The active category codes of each level (PDM / PRO, SPR / SOP, IK, ... / FR, CS, ...).</summary>
            public string[] LevelCategories { get; set; }
            /// <summary>The documents of each level.</summary>
            public int[] LevelDocuments { get; set; }
            public int Documents { get; set; }
            public string ChangedBy { get; set; }
            public DateTime? ChangedDt { get; set; }
            /// <summary>A change waiting for its effective date, or null.</summary>
            public int? ScheduledLogId { get; set; }
            public string[] ScheduledFormats { get; set; }
            public DateTime? ScheduledDate { get; set; }
            public string ScheduledReason { get; set; }
            public string ScheduledBy { get; set; }
        }

        /// <summary>The template of Level 1-4 (index 0-3): the New Document form asks the parts it uses ({PROCESS}).</summary>
        public static string[] Templates(DBContext db) =>
            OrgChangeService.Query(db, "SELECT dbo.fn_NumberFormat_Template(L.N) AS T FROM (VALUES (1), (2), (3), (4)) L (N) ORDER BY L.N")
                .Select(r => r["T"] as string).ToArray();

        // ---- Effective date of a change (P7, 2026-11-25) ----
        // A change may wait for the date the revised numbering guideline takes effect. Until then it is
        // SCHEDULED in the log; fn_NumberLevel_Format uses it from its date on, and ApplyDue moves it
        // into TB_M_NUMBER_LEVEL (APPLIED) the next time the formats are read.

        /// <summary>Moves a scheduled change whose date has come into the levels.</summary>
        public static void ApplyDue(DBContext db) =>
            OrgChangeService.Execute(db, @"
                ;WITH DUE AS (
                    SELECT TOP 1 REPLACE(G.NEW_FORMATS, ',', '.') AS P, G.CHANGED_BY
                    FROM dbo.TB_M_NUMBER_LEVEL_LOG G
                    WHERE G.STATUS = 'SCHEDULED' AND G.EFFECTIVE_DATE <= CAST(GETDATE() AS DATE)
                    ORDER BY G.EFFECTIVE_DATE DESC, G.LOG_ID DESC)
                UPDATE L SET FORMAT_CODE = PARSENAME(D.P, 5 - L.LEVEL_CODE), CHANGED_BY = D.CHANGED_BY, CHANGED_DT = GETDATE()
                FROM dbo.TB_M_NUMBER_LEVEL L CROSS JOIN DUE D;
                UPDATE dbo.TB_M_NUMBER_LEVEL_LOG SET STATUS = 'APPLIED'
                WHERE STATUS = 'SCHEDULED' AND EFFECTIVE_DATE <= CAST(GETDATE() AS DATE);");

        /// <summary>The format of every level, the last change and a change scheduled for later.</summary>
        public static LevelFormats Get(DBContext db)
        {
            ApplyDue(db);
            var levels = OrgChangeService.Query(db, @"
                SELECT L.N, dbo.fn_NumberLevel_Format(L.N) AS FORMAT_CODE, dbo.fn_NumberFormat_Template(L.N) AS TEMPLATE,
                       (SELECT STRING_AGG(D.DOCUMENT_CODE, ', ') WITHIN GROUP (ORDER BY D.DOCUMENT_CODE) FROM dbo.TB_M_DOCUMENT D
                        WHERE D.LEVEL = L.N AND ISNULL(D.DELETE_FLAG, 0) = 0) AS CATEGORIES,
                       (SELECT COUNT(DISTINCT D.DOCUMENT_CODE) FROM dbo.TB_R_DOCUMENT D
                        WHERE D.LEVEL_CODE = L.N AND ISNULL(D.DELETE_FLAG, 0) = 0) AS DOCUMENTS
                FROM (VALUES (1), (2), (3), (4)) L (N) ORDER BY L.N");
            var last = OrgChangeService.Query(db, @"
                SELECT TOP 1 ISNULL(U.FULL_NAME, G.CHANGED_BY) AS CHANGED_BY, G.CHANGED_DT
                FROM dbo.TB_M_NUMBER_LEVEL_LOG G LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = G.CHANGED_BY
                WHERE G.STATUS = 'APPLIED' ORDER BY G.LOG_ID DESC").FirstOrDefault();
            var next = OrgChangeService.Query(db, @"
                SELECT TOP 1 G.LOG_ID, G.NEW_FORMATS, G.EFFECTIVE_DATE, G.REASON, ISNULL(U.FULL_NAME, G.CHANGED_BY) AS CHANGED_BY
                FROM dbo.TB_M_NUMBER_LEVEL_LOG G LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = G.CHANGED_BY
                WHERE G.STATUS = 'SCHEDULED' ORDER BY G.EFFECTIVE_DATE, G.LOG_ID").FirstOrDefault();
            return new LevelFormats
            {
                Formats = levels.Select(r => r["FORMAT_CODE"] as string).ToArray(),
                Templates = levels.Select(r => r["TEMPLATE"] as string).ToArray(),
                LevelCategories = levels.Select(r => r["CATEGORIES"] as string).ToArray(),
                LevelDocuments = levels.Select(r => Convert.ToInt32(r["DOCUMENTS"])).ToArray(),
                Documents = levels.Sum(r => Convert.ToInt32(r["DOCUMENTS"])),
                ChangedBy = last?["CHANGED_BY"] as string,
                ChangedDt = last?["CHANGED_DT"] as DateTime?,
                ScheduledLogId = next?["LOG_ID"] as int?,
                ScheduledFormats = (next?["NEW_FORMATS"] as string)?.Split(','),
                ScheduledDate = next?["EFFECTIVE_DATE"] as DateTime?,
                ScheduledReason = next?["REASON"] as string,
                ScheduledBy = next?["CHANGED_BY"] as string
            };
        }

        /// <summary>
        /// Changes the number format of the levels and logs it with its reason. Returns an error message,
        /// or null when saved. Numbers already given stay; the new format numbers new documents.
        /// effectiveDate: the day the new format starts - today or empty = at once; a later day =
        /// scheduled, the current format stays until then. One scheduled change at a time.
        /// </summary>
        public static string Save(DBContext db, IList<string> formats, string reason, string user, DateTime? effectiveDate = null)
        {
            reason = (reason ?? "").Trim();
            if (reason.Length < 5) return "Give the reason for the change (e.g. the guideline and its revision).";
            DateTime today = DateTime.Today;
            DateTime effective = (effectiveDate ?? today).Date;
            if (effective < today) return "The effective date cannot be in the past: numbers already given stay as they are.";
            if (effective > today.AddYears(2)) return "The effective date is too far ahead (2 years at most).";
            var now = Get(db);
            if (now.ScheduledLogId != null)
                return "A change is already scheduled for " + now.ScheduledDate.Value.ToString("dd MMM yyyy")
                    + ". Cancel it first, then save the new one.";

            // active formats offered for the level; the one in use may stay
            var library = NumberFormatService.List(db);
            var chosen = new string[4];
            for (int i = 0; i < 4; i++)
            {
                string p = (formats != null && i < formats.Count ? formats[i] : null)?.Trim().ToUpperInvariant();
                var f = library.FirstOrDefault(x => x.Code == p);
                if (f == null) return "Level " + (i + 1) + ": choose a number format.";
                bool unchanged = p == now.Formats[i];
                if (!unchanged && !f.Active) return "Level " + (i + 1) + ": format " + p + " is inactive.";
                if (!unchanged && !f.Levels.Contains(i + 1)) return "Level " + (i + 1) + ": format " + p + " is not for this level.";
                chosen[i] = p;
            }
            if (chosen.SequenceEqual(now.Formats)) return "Nothing changed.";

            bool atOnce = effective == today;
            OrgChangeService.Execute(db, (atOnce ? @"UPDATE dbo.TB_M_NUMBER_LEVEL SET FORMAT_CODE = CASE LEVEL_CODE WHEN 1 THEN @P1 WHEN 2 THEN @P2
                    WHEN 3 THEN @P3 ELSE @P4 END, CHANGED_BY = @U, CHANGED_DT = GETDATE() WHERE LEVEL_CODE BETWEEN 1 AND 4;" : "") + @"
                INSERT INTO dbo.TB_M_NUMBER_LEVEL_LOG (OLD_FORMATS, NEW_FORMATS, REASON, DOCUMENTS, CHANGED_BY, CHANGED_DT, EFFECTIVE_DATE, STATUS)
                VALUES (@OLD, @NEW, @R, @D, @U, GETDATE(), @E, @S);",
                ("@P1", chosen[0]), ("@P2", chosen[1]), ("@P3", chosen[2]), ("@P4", chosen[3]),
                ("@OLD", string.Join(",", now.Formats)), ("@NEW", string.Join(",", chosen)), ("@R", reason),
                ("@D", now.Documents), ("@U", user), ("@E", effective), ("@S", atOnce ? "APPLIED" : "SCHEDULED"));
            return null;
        }

        /// <summary>The company code the numbers start with (MSystem COMPANY_CODE; HMMI first), for the examples.</summary>
        public static string CompanyCode(DBContext db) =>
            (OrgChangeService.Scalar(db, @"SELECT TOP 1 SYSTEM_CODE FROM dbo.TB_M_SYSTEM WHERE SYSTEM_TYPE = 'COMPANY_CODE'
                ORDER BY CASE WHEN SYSTEM_CODE = 'HMMI' THEN 0 ELSE 1 END, SYSTEM_CODE") as string) ?? "HMMI";

        /// <summary>Withdraws a change still waiting for its date. Returns an error, or null.</summary>
        public static string CancelScheduled(DBContext db, int logId, string user)
        {
            ApplyDue(db);
            int n = OrgChangeService.Execute(db, @"UPDATE dbo.TB_M_NUMBER_LEVEL_LOG
                SET STATUS = 'CANCELLED', CANCELLED_BY = @U, CANCELLED_DT = GETDATE()
                WHERE LOG_ID = @ID AND STATUS = 'SCHEDULED'", ("@ID", logId), ("@U", user));
            return n == 0 ? "This change is no longer scheduled (it may already be in force)." : null;
        }

        /// <summary>The format changes, newest first, with their effective date and status.</summary>
        public static List<Dictionary<string, object>> Log(DBContext db)
        {
            ApplyDue(db);
            return OrgChangeService.Query(db, @"SELECT G.LOG_ID, G.OLD_FORMATS, G.NEW_FORMATS, G.REASON, G.DOCUMENTS, G.CHANGED_DT,
                    G.CHANGED_BY, ISNULL(U.FULL_NAME, G.CHANGED_BY) AS CHANGED_BY_NAME,
                    ISNULL(G.EFFECTIVE_DATE, CAST(G.CHANGED_DT AS DATE)) AS EFFECTIVE_DATE, ISNULL(G.STATUS, 'APPLIED') AS STATUS,
                    G.CANCELLED_DT, ISNULL(CU.FULL_NAME, G.CANCELLED_BY) AS CANCELLED_BY_NAME
                FROM dbo.TB_M_NUMBER_LEVEL_LOG G
                LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = G.CHANGED_BY
                LEFT JOIN dbo.TB_M_USER CU ON CU.USERNAME = G.CANCELLED_BY
                ORDER BY G.LOG_ID DESC");
        }

        // ---- Number mapping report (P7, 2026-11-25) ----

        public class NumberMapRow
        {
            public string OldCode { get; set; }
            public string NewCode { get; set; }
            /// <summary>The number in use today when it was changed again later (A -> B -> C: C).</summary>
            public string CurrentCode { get; set; }
            public string Title { get; set; }
            public string Category { get; set; }
            public int? Level { get; set; }
            public string Department { get; set; }
            public int? Revision { get; set; }
            public DateTime? ChangedDt { get; set; }
            public string ChangedBy { get; set; }
            /// <summary>Status of the revision that took the new number: until it is approved the old number is in force.</summary>
            public string Status { get; set; }
            public string StatusCode { get; set; }
        }

        /// <summary>
        /// Old number -> new number of every document renumbered at a revision (PREVIOUS_DOCUMENT_CODE,
        /// Organization Change tahap 3): one row per change, at the first revision that carried the new
        /// number. Filter: the date of that revision.
        /// </summary>
        public static List<NumberMapRow> NumberMapping(DBContext db, DateTime? from, DateTime? to)
        {
            var rows = OrgChangeService.Query(db, @"
                ;WITH R AS (
                    SELECT D.DOCUMENT_CODE, D.PREVIOUS_DOCUMENT_CODE, D.DOCUMENT_TRANSACTION_NAME, D.DOCUMENT_ID,
                           D.LEVEL_CODE, D.DEPARTMENT_NAME, D.REVISION, D.STATUS, D.CREATED_BY, D.CREATED_DT
                    FROM dbo.TB_R_DOCUMENT D
                    WHERE D.PREVIOUS_DOCUMENT_CODE IS NOT NULL AND D.PREVIOUS_DOCUMENT_CODE <> D.DOCUMENT_CODE AND ISNULL(D.DELETE_FLAG, 0) = 0
                    UNION ALL
                    SELECT H.DOCUMENT_CODE, H.PREVIOUS_DOCUMENT_CODE, H.DOCUMENT_TRANSACTION_NAME, H.DOCUMENT_ID,
                           H.LEVEL_CODE, H.DEPARTMENT_NAME, H.REVISION, H.STATUS, H.CREATED_BY, H.CREATED_DT
                    FROM dbo.TB_R_DOCUMENT_HISTORY H
                    WHERE H.PREVIOUS_DOCUMENT_CODE IS NOT NULL AND H.PREVIOUS_DOCUMENT_CODE <> H.DOCUMENT_CODE),
                F AS (
                    SELECT R.*, ROW_NUMBER() OVER (PARTITION BY R.DOCUMENT_CODE, R.PREVIOUS_DOCUMENT_CODE
                                                   ORDER BY R.REVISION, R.CREATED_DT) AS RN
                    FROM R)
                SELECT F.PREVIOUS_DOCUMENT_CODE, F.DOCUMENT_CODE, F.DOCUMENT_TRANSACTION_NAME,
                       C.DOCUMENT_CODE AS CATEGORY, F.LEVEL_CODE, F.DEPARTMENT_NAME, F.REVISION, F.CREATED_DT,
                       ISNULL(U.FULL_NAME, F.CREATED_BY) AS CREATED_BY_NAME,
                       -- the revision with the new number as it stands now (it may have been approved since)
                       ISNULL(CUR.STATUS, F.STATUS) AS STATUS, ISNULL(S.SYSTEM_VALUE, ISNULL(CUR.STATUS, F.STATUS)) AS STATUS_NAME
                FROM F
                LEFT JOIN dbo.TB_M_DOCUMENT C ON C.DOCUMENT_ID = F.DOCUMENT_ID
                LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = F.CREATED_BY
                OUTER APPLY (SELECT TOP 1 X.STATUS FROM dbo.TB_R_DOCUMENT X
                             WHERE X.DOCUMENT_CODE = F.DOCUMENT_CODE AND X.REVISION = F.REVISION AND ISNULL(X.DELETE_FLAG, 0) = 0) CUR
                LEFT JOIN dbo.TB_M_SYSTEM S ON S.SYSTEM_TYPE = 'DOC_STATUS' AND S.SYSTEM_CODE = ISNULL(CUR.STATUS, F.STATUS)
                WHERE F.RN = 1
                  AND (@FROM IS NULL OR F.CREATED_DT >= @FROM)
                  AND (@TO IS NULL OR F.CREATED_DT < DATEADD(DAY, 1, @TO))
                ORDER BY F.CREATED_DT DESC, F.PREVIOUS_DOCUMENT_CODE",
                ("@FROM", (object)from?.Date ?? DBNull.Value), ("@TO", (object)to?.Date ?? DBNull.Value))
            .Select(r => new NumberMapRow
            {
                OldCode = r["PREVIOUS_DOCUMENT_CODE"] as string,
                NewCode = r["DOCUMENT_CODE"] as string,
                Title = r["DOCUMENT_TRANSACTION_NAME"] as string,
                Category = r["CATEGORY"] as string,
                Level = r["LEVEL_CODE"] is int l ? l : (int?)null,
                Department = r["DEPARTMENT_NAME"] as string,
                Revision = r["REVISION"] is int v ? v : (int?)null,
                ChangedDt = r["CREATED_DT"] as DateTime?,
                ChangedBy = r["CREATED_BY_NAME"] as string,
                StatusCode = r["STATUS"] as string,
                Status = r["STATUS_NAME"] as string
            }).ToList();

            // follow later changes forward (A -> B, then B -> C: A and B are both known as C today)
            var next = rows.GroupBy(r => r.OldCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.ChangedDt).First().NewCode, StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                string code = row.NewCode;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { row.OldCode };
                while (next.TryGetValue(code, out string later) && seen.Add(code)) code = later;
                row.CurrentCode = code;
            }
            return rows;
        }
    }
}
