using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// Management System (2026-11-19): QMS, K3L, ... (TB_M_MGMT_SYSTEM, SQL/ManagementSystem_Migration.sql).
    /// A document belongs to one system. NUMBER_CODE goes into Level 1-2 numbers in place of the
    /// year / process code; an archived system takes no new documents; when a system lists its
    /// CREATORs only they may create its documents (sp_DocumentMaintenance_Insert checks it too).
    /// </summary>
    public static class MgmtSystemService
    {
        public class Option
        {
            public string Code { get; set; }
            public string Name { get; set; }
            public string NumberCode { get; set; }
            /// <summary>Number format of Level 1-4 (index 0-3): a TB_M_NUMBER_FORMAT code - the former
            /// patterns COMPANY_YEAR ... PARENT are built-in formats (P2 2026-11-20, P9 2026-11-26).</summary>
            public string[] Patterns { get; set; }
            /// <summary>The template of each level's format, e.g. {COMPANY}/{CATEGORY}/{YEAR}/{SEQ:3} (P9):
            /// the form asks the parts it uses ({PROCESS}, {PARENT}).</summary>
            public string[] Templates { get; set; }
        }

        // the effective pattern per level, defaults included, as the generator uses it
        private const string PatternColumns = @"
                       dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 1) AS P1, dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 2) AS P2,
                       dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 3) AS P3, dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 4) AS P4,
                       dbo.fn_NumberFormat_Template(S.MGMT_SYSTEM_CODE, 1) AS T1, dbo.fn_NumberFormat_Template(S.MGMT_SYSTEM_CODE, 2) AS T2,
                       dbo.fn_NumberFormat_Template(S.MGMT_SYSTEM_CODE, 3) AS T3, dbo.fn_NumberFormat_Template(S.MGMT_SYSTEM_CODE, 4) AS T4";

        private static Option ToOption(Dictionary<string, object> r) => new Option
        {
            Code = r["MGMT_SYSTEM_CODE"] as string,
            Name = r["MGMT_SYSTEM_NAME"] as string,
            NumberCode = r["NUMBER_CODE"] as string,
            Patterns = new[] { r["P1"] as string, r["P2"] as string, r["P3"] as string, r["P4"] as string },
            Templates = new[] { r["T1"] as string, r["T2"] as string, r["T3"] as string, r["T4"] as string }
        };

        /// <summary>
        /// Active systems the user may create documents in, QMS first: open to everyone, or the user
        /// sits in a creating department or is a named creator (P6, 2026-11-25; the minimum maker
        /// per level comes from Approval Workflow Setup).
        /// </summary>
        public static List<Option> CreatableSystems(DBContext db, string username) =>
            OrgChangeService.Query(db, @"
                SELECT S.MGMT_SYSTEM_CODE, S.MGMT_SYSTEM_NAME, S.NUMBER_CODE," + PatternColumns + @"
                FROM dbo.TB_M_MGMT_SYSTEM S
                WHERE S.IS_ACTIVE = 1 AND dbo.fn_MgmtSystem_CreateDenied(@U, S.MGMT_SYSTEM_CODE) IS NULL
                ORDER BY S.SORT_NO, S.MGMT_SYSTEM_CODE", ("@U", username ?? ""))
            .Select(ToOption).ToList();

        /// <summary>Every system (active or archived), for filters and the master page.</summary>
        public static List<Option> AllSystems(DBContext db) =>
            OrgChangeService.Query(db, "SELECT S.MGMT_SYSTEM_CODE, S.MGMT_SYSTEM_NAME, S.NUMBER_CODE," + PatternColumns +
                " FROM dbo.TB_M_MGMT_SYSTEM S ORDER BY S.SORT_NO, S.MGMT_SYSTEM_CODE")
            .Select(ToOption).ToList();

        /// <summary>Document Control of this system (fn_User_IsDocumentControlFor, IMS tahap 2).</summary>
        public static bool IsDocumentControlFor(DBContext db, string username, string system) =>
            !string.IsNullOrEmpty(username) && OrgChangeService.Scalar(db, "SELECT dbo.fn_User_IsDocumentControlFor(@U, @S)", ("@U", username), ("@S", system)) is bool b && b;

        /// <summary>The system of a document (its current revision), with its name.</summary>
        public static Option OfDocument(DBContext db, string documentCode)
        {
            var r = OrgChangeService.Query(db, @"
                SELECT TOP 1 S.MGMT_SYSTEM_CODE, S.MGMT_SYSTEM_NAME, S.NUMBER_CODE," + PatternColumns + @"
                FROM dbo.TB_R_DOCUMENT D JOIN dbo.TB_M_MGMT_SYSTEM S ON S.MGMT_SYSTEM_CODE = ISNULL(D.MGMT_SYSTEM, 'QMS')
                WHERE D.DOCUMENT_CODE = @C AND ISNULL(D.DELETE_FLAG, 0) = 0 ORDER BY D.REVISION DESC", ("@C", documentCode)).FirstOrDefault();
            return r == null ? null : ToOption(r);
        }

        // ---- Number pattern per system and level (P2 2026-11-20; set in Document Numbering, P5 2026-11-21) ----

        /// <summary>Whether a level of the system builds its number on the system's number code
        /// (now, or in a change scheduled for later - P7).</summary>
        public static bool UsesNumberCode(DBContext db, string system) =>
            Convert.ToInt32(OrgChangeService.Scalar(db, @"SELECT COUNT(*) FROM dbo.TB_M_NUMBER_FORMAT F
                WHERE CHARINDEX('{SYSTEM}', F.TEMPLATE) > 0
                  AND (F.FORMAT_CODE IN (SELECT dbo.fn_MgmtSystem_NumberPattern(@C, L.N) FROM (VALUES (1), (2), (3), (4)) L (N))
                       OR EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG G WHERE G.MGMT_SYSTEM_CODE = @C AND G.STATUS = 'SCHEDULED'
                                  AND ',' + G.NEW_PATTERNS + ',' LIKE '%,' + F.FORMAT_CODE + ',%'))",
                ("@C", system))) > 0;

        // ---- Effective date of a pattern change (P7, 2026-11-25) ----
        // A change may wait for the date the revised numbering guideline takes effect. Until then it is
        // SCHEDULED in TB_M_MGMT_SYSTEM_PATTERN_LOG; fn_MgmtSystem_NumberPattern uses it from its date
        // on, and ApplyDuePatterns moves it into TB_M_MGMT_SYSTEM (APPLIED) the next time it is read.

        /// <summary>Moves scheduled changes whose date has come into the system's patterns.</summary>
        public static void ApplyDuePatterns(DBContext db) =>
            OrgChangeService.Execute(db, @"
                ;WITH DUE AS (
                    SELECT G.LOG_ID, G.MGMT_SYSTEM_CODE, REPLACE(G.NEW_PATTERNS, ',', '.') AS P,
                           ROW_NUMBER() OVER (PARTITION BY G.MGMT_SYSTEM_CODE ORDER BY G.EFFECTIVE_DATE DESC, G.LOG_ID DESC) AS RN
                    FROM dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG G
                    WHERE G.STATUS = 'SCHEDULED' AND G.EFFECTIVE_DATE <= CAST(GETDATE() AS DATE))
                UPDATE S SET NUMBER_PATTERN_L1 = PARSENAME(D.P, 4), NUMBER_PATTERN_L2 = PARSENAME(D.P, 3),
                             NUMBER_PATTERN_L3 = PARSENAME(D.P, 2), NUMBER_PATTERN_L4 = PARSENAME(D.P, 1)
                FROM dbo.TB_M_MGMT_SYSTEM S JOIN DUE D ON D.MGMT_SYSTEM_CODE = S.MGMT_SYSTEM_CODE AND D.RN = 1;
                UPDATE dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG SET STATUS = 'APPLIED'
                WHERE STATUS = 'SCHEDULED' AND EFFECTIVE_DATE <= CAST(GETDATE() AS DATE);");

        public class PatternRow
        {
            public string Code { get; set; }
            public string Name { get; set; }
            public string NumberCode { get; set; }
            public bool Active { get; set; }
            public int Documents { get; set; }
            public string[] Patterns { get; set; }
            /// <summary>A category code of the system per level, for the example number (MN for K3L Level 1).</summary>
            public string[] SampleCodes { get; set; }
            public string ChangedBy { get; set; }
            public DateTime? ChangedDt { get; set; }
            /// <summary>A change waiting for its effective date (P7), or null.</summary>
            public int? ScheduledLogId { get; set; }
            public string[] ScheduledPatterns { get; set; }
            public DateTime? ScheduledDate { get; set; }
            public string ScheduledReason { get; set; }
            public string ScheduledBy { get; set; }
            /// <summary>The category codes of each level (PDM / PRO / SOP, IK, ACU / FR, CS), for the cards (P8).</summary>
            public string[] LevelCategories { get; set; }
            /// <summary>The template of each level's format (P9).</summary>
            public string[] Templates { get; set; }
        }

        /// <summary>Every system with its effective pattern per level, the last pattern change and a
        /// change scheduled for later.</summary>
        public static List<PatternRow> PatternRows(DBContext db)
        {
            ApplyDuePatterns(db);
            return OrgChangeService.Query(db, @"
                SELECT S.MGMT_SYSTEM_CODE, S.MGMT_SYSTEM_NAME, S.NUMBER_CODE, S.IS_ACTIVE," + PatternColumns + @",
                       (SELECT COUNT(DISTINCT D.DOCUMENT_CODE) FROM dbo.TB_R_DOCUMENT D
                        WHERE ISNULL(D.MGMT_SYSTEM, 'QMS') = S.MGMT_SYSTEM_CODE AND ISNULL(D.DELETE_FLAG, 0) = 0) AS DOCUMENTS,
                       L.CHANGED_BY, L.CHANGED_DT,
                       N.LOG_ID AS N_ID, N.NEW_PATTERNS AS N_PATTERNS, N.EFFECTIVE_DATE AS N_DATE, N.REASON AS N_REASON,
                       ISNULL(NU.FULL_NAME, N.CHANGED_BY) AS N_BY,
                       (SELECT STRING_AGG(D.DOCUMENT_CODE, ', ') WITHIN GROUP (ORDER BY D.DOCUMENT_CODE) FROM dbo.TB_M_DOCUMENT D
                        WHERE ISNULL(D.MGMT_SYSTEM, 'QMS') = S.MGMT_SYSTEM_CODE AND D.LEVEL = 1 AND ISNULL(D.DELETE_FLAG, 0) = 0) AS K1,
                       (SELECT STRING_AGG(D.DOCUMENT_CODE, ', ') WITHIN GROUP (ORDER BY D.DOCUMENT_CODE) FROM dbo.TB_M_DOCUMENT D
                        WHERE ISNULL(D.MGMT_SYSTEM, 'QMS') = S.MGMT_SYSTEM_CODE AND D.LEVEL = 2 AND ISNULL(D.DELETE_FLAG, 0) = 0) AS K2,
                       (SELECT STRING_AGG(D.DOCUMENT_CODE, ', ') WITHIN GROUP (ORDER BY D.DOCUMENT_CODE) FROM dbo.TB_M_DOCUMENT D
                        WHERE ISNULL(D.MGMT_SYSTEM, 'QMS') = S.MGMT_SYSTEM_CODE AND D.LEVEL = 3 AND ISNULL(D.DELETE_FLAG, 0) = 0) AS K3,
                       (SELECT STRING_AGG(D.DOCUMENT_CODE, ', ') WITHIN GROUP (ORDER BY D.DOCUMENT_CODE) FROM dbo.TB_M_DOCUMENT D
                        WHERE ISNULL(D.MGMT_SYSTEM, 'QMS') = S.MGMT_SYSTEM_CODE AND D.LEVEL = 4 AND ISNULL(D.DELETE_FLAG, 0) = 0) AS K4,
                       C1.CODE AS C1, C2.CODE AS C2, C3.CODE AS C3, C4.CODE AS C4
                FROM dbo.TB_M_MGMT_SYSTEM S
                OUTER APPLY (SELECT TOP 1 CHANGED_BY, CHANGED_DT FROM dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG G
                             WHERE G.MGMT_SYSTEM_CODE = S.MGMT_SYSTEM_CODE AND G.STATUS = 'APPLIED' ORDER BY G.LOG_ID DESC) L
                OUTER APPLY (SELECT TOP 1 LOG_ID, NEW_PATTERNS, EFFECTIVE_DATE, REASON, CHANGED_BY FROM dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG G
                             WHERE G.MGMT_SYSTEM_CODE = S.MGMT_SYSTEM_CODE AND G.STATUS = 'SCHEDULED' ORDER BY G.EFFECTIVE_DATE, G.LOG_ID) N
                LEFT JOIN dbo.TB_M_USER NU ON NU.USERNAME = N.CHANGED_BY
                OUTER APPLY dbo.fn_MgmtSystem_SampleCode(S.MGMT_SYSTEM_CODE, 1) C1
                OUTER APPLY dbo.fn_MgmtSystem_SampleCode(S.MGMT_SYSTEM_CODE, 2) C2
                OUTER APPLY dbo.fn_MgmtSystem_SampleCode(S.MGMT_SYSTEM_CODE, 3) C3
                OUTER APPLY dbo.fn_MgmtSystem_SampleCode(S.MGMT_SYSTEM_CODE, 4) C4
                ORDER BY S.SORT_NO, S.MGMT_SYSTEM_CODE")
            .Select(r => new PatternRow
            {
                Code = r["MGMT_SYSTEM_CODE"] as string,
                Name = r["MGMT_SYSTEM_NAME"] as string,
                NumberCode = r["NUMBER_CODE"] as string,
                Active = Convert.ToBoolean(r["IS_ACTIVE"]),
                Documents = Convert.ToInt32(r["DOCUMENTS"]),
                Patterns = new[] { r["P1"] as string, r["P2"] as string, r["P3"] as string, r["P4"] as string },
                Templates = new[] { r["T1"] as string, r["T2"] as string, r["T3"] as string, r["T4"] as string },
                SampleCodes = new[] { r["C1"] as string, r["C2"] as string, r["C3"] as string, r["C4"] as string },
                ChangedBy = r["CHANGED_BY"] as string,
                ChangedDt = r["CHANGED_DT"] as DateTime?,
                ScheduledLogId = r["N_ID"] is int id ? id : (int?)null,
                ScheduledPatterns = (r["N_PATTERNS"] as string)?.Split(','),
                ScheduledDate = r["N_DATE"] as DateTime?,
                ScheduledReason = r["N_REASON"] as string,
                ScheduledBy = r["N_BY"] as string,
                LevelCategories = new[] { r["K1"] as string, r["K2"] as string, r["K3"] as string, r["K4"] as string }
            }).ToList();
        }

        /// <summary>
        /// Changes the number pattern of a system and logs it with its reason. Returns an error message,
        /// or null when saved. Numbers already given stay; the new pattern numbers new documents.
        /// effectiveDate: the day the new pattern starts (P7) - today or empty = at once; a later day =
        /// scheduled, the current pattern stays until then. One scheduled change per system.
        /// </summary>
        public static string SavePatterns(DBContext db, string system, IList<string> patterns, string reason, string user, DateTime? effectiveDate = null)
        {
            reason = (reason ?? "").Trim();
            if (reason.Length < 5) return "Give the reason for the change (e.g. the guideline and its revision).";
            DateTime today = DateTime.Today;
            DateTime effective = (effectiveDate ?? today).Date;
            if (effective < today) return "The effective date cannot be in the past: numbers already given stay as they are.";
            if (effective > today.AddYears(2)) return "The effective date is too far ahead (2 years at most).";
            var row = PatternRows(db).FirstOrDefault(r => r.Code == system);
            if (row == null) return "Management system " + system + " not found.";
            if (row.ScheduledLogId != null)
                return system + " already has a change scheduled for " + row.ScheduledDate.Value.ToString("dd MMM yyyy")
                    + ". Cancel it first, then save the new one.";

            // the formats (P9): active ones offered for the level; one using {SYSTEM} needs the system's number code
            var formats = NumberFormatService.List(db);
            var chosen = new string[4];
            for (int i = 0; i < 4; i++)
            {
                string p = (patterns != null && i < patterns.Count ? patterns[i] : null)?.Trim().ToUpperInvariant();
                var f = formats.FirstOrDefault(x => x.Code == p);
                if (f == null) return "Level " + (i + 1) + ": choose a number format.";
                bool unchanged = p == row.Patterns[i];
                if (!unchanged && !f.Active) return "Level " + (i + 1) + ": format " + p + " is inactive.";
                if (!unchanged && !f.Levels.Contains(i + 1)) return "Level " + (i + 1) + ": format " + p + " is not for this level.";
                if (string.IsNullOrEmpty(row.NumberCode) && f.Template.Contains("{SYSTEM}"))
                    return "Level " + (i + 1) + ": this format uses the number code; " + system + " has none (Management System).";
                chosen[i] = p;
            }
            if (chosen.SequenceEqual(row.Patterns)) return "Nothing changed.";

            bool now = effective == today;
            OrgChangeService.Execute(db, (now ? @"UPDATE dbo.TB_M_MGMT_SYSTEM SET NUMBER_PATTERN_L1 = @P1, NUMBER_PATTERN_L2 = @P2,
                    NUMBER_PATTERN_L3 = @P3, NUMBER_PATTERN_L4 = @P4, CHANGED_BY = @U, CHANGED_DT = GETDATE() WHERE MGMT_SYSTEM_CODE = @C;" : "") + @"
                INSERT INTO dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG (MGMT_SYSTEM_CODE, OLD_PATTERNS, NEW_PATTERNS, REASON, DOCUMENTS, CHANGED_BY, CHANGED_DT, EFFECTIVE_DATE, STATUS)
                VALUES (@C, @OLD, @NEW, @R, @D, @U, GETDATE(), @E, @S);",
                ("@C", system), ("@P1", chosen[0]), ("@P2", chosen[1]), ("@P3", chosen[2]), ("@P4", chosen[3]),
                ("@OLD", string.Join(",", row.Patterns)), ("@NEW", string.Join(",", chosen)), ("@R", reason),
                ("@D", row.Documents), ("@U", user), ("@E", effective), ("@S", now ? "APPLIED" : "SCHEDULED"));
            return null;
        }

        /// <summary>The company code the numbers start with (MSystem COMPANY_CODE; HMMI first), for the examples.</summary>
        public static string CompanyCode(DBContext db) =>
            (OrgChangeService.Scalar(db, @"SELECT TOP 1 SYSTEM_CODE FROM dbo.TB_M_SYSTEM WHERE SYSTEM_TYPE = 'COMPANY_CODE'
                ORDER BY CASE WHEN SYSTEM_CODE = 'HMMI' THEN 0 ELSE 1 END, SYSTEM_CODE") as string) ?? "HMMI";

        /// <summary>Withdraws a change still waiting for its date (P7). Returns an error, or null.</summary>
        public static string CancelScheduledPattern(DBContext db, string system, int logId, string user)
        {
            ApplyDuePatterns(db);
            int n = OrgChangeService.Execute(db, @"UPDATE dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG
                SET STATUS = 'CANCELLED', CANCELLED_BY = @U, CANCELLED_DT = GETDATE()
                WHERE LOG_ID = @ID AND MGMT_SYSTEM_CODE = @C AND STATUS = 'SCHEDULED'",
                ("@ID", logId), ("@C", system), ("@U", user));
            return n == 0 ? "This change is no longer scheduled (it may already be in force)." : null;
        }

        /// <summary>The pattern changes of a system, newest first, with their effective date and status.</summary>
        public static List<Dictionary<string, object>> PatternLog(DBContext db, string system)
        {
            ApplyDuePatterns(db);
            return OrgChangeService.Query(db, @"SELECT G.LOG_ID, G.OLD_PATTERNS, G.NEW_PATTERNS, G.REASON, G.DOCUMENTS, G.CHANGED_DT,
                    G.CHANGED_BY, ISNULL(U.FULL_NAME, G.CHANGED_BY) AS CHANGED_BY_NAME,
                    ISNULL(G.EFFECTIVE_DATE, CAST(G.CHANGED_DT AS DATE)) AS EFFECTIVE_DATE, ISNULL(G.STATUS, 'APPLIED') AS STATUS,
                    G.CANCELLED_DT, ISNULL(CU.FULL_NAME, G.CANCELLED_BY) AS CANCELLED_BY_NAME
                FROM dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG G
                LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = G.CHANGED_BY
                LEFT JOIN dbo.TB_M_USER CU ON CU.USERNAME = G.CANCELLED_BY
                WHERE G.MGMT_SYSTEM_CODE = @C ORDER BY G.LOG_ID DESC", ("@C", system));
        }

        // ---- Number mapping report (P7, 2026-11-25) ----

        public class NumberMapRow
        {
            public string OldCode { get; set; }
            public string NewCode { get; set; }
            /// <summary>The number in use today when it was changed again later (A -> B -> C: C).</summary>
            public string CurrentCode { get; set; }
            public string Title { get; set; }
            public string System { get; set; }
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
        /// number. Filters: system (empty = all) and the date of that revision.
        /// </summary>
        public static List<NumberMapRow> NumberMapping(DBContext db, string system, DateTime? from, DateTime? to)
        {
            var rows = OrgChangeService.Query(db, @"
                ;WITH R AS (
                    SELECT D.DOCUMENT_CODE, D.PREVIOUS_DOCUMENT_CODE, D.DOCUMENT_TRANSACTION_NAME, D.MGMT_SYSTEM, D.DOCUMENT_ID,
                           D.LEVEL_CODE, D.DEPARTMENT_NAME, D.REVISION, D.STATUS, D.CREATED_BY, D.CREATED_DT
                    FROM dbo.TB_R_DOCUMENT D
                    WHERE D.PREVIOUS_DOCUMENT_CODE IS NOT NULL AND D.PREVIOUS_DOCUMENT_CODE <> D.DOCUMENT_CODE AND ISNULL(D.DELETE_FLAG, 0) = 0
                    UNION ALL
                    SELECT H.DOCUMENT_CODE, H.PREVIOUS_DOCUMENT_CODE, H.DOCUMENT_TRANSACTION_NAME, H.MGMT_SYSTEM, H.DOCUMENT_ID,
                           H.LEVEL_CODE, H.DEPARTMENT_NAME, H.REVISION, H.STATUS, H.CREATED_BY, H.CREATED_DT
                    FROM dbo.TB_R_DOCUMENT_HISTORY H
                    WHERE H.PREVIOUS_DOCUMENT_CODE IS NOT NULL AND H.PREVIOUS_DOCUMENT_CODE <> H.DOCUMENT_CODE),
                F AS (
                    SELECT R.*, ROW_NUMBER() OVER (PARTITION BY R.DOCUMENT_CODE, R.PREVIOUS_DOCUMENT_CODE
                                                   ORDER BY R.REVISION, R.CREATED_DT) AS RN
                    FROM R)
                SELECT F.PREVIOUS_DOCUMENT_CODE, F.DOCUMENT_CODE, F.DOCUMENT_TRANSACTION_NAME, ISNULL(F.MGMT_SYSTEM, 'QMS') AS MGMT_SYSTEM,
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
                  AND (@SYS = '' OR ISNULL(F.MGMT_SYSTEM, 'QMS') = @SYS)
                  AND (@FROM IS NULL OR F.CREATED_DT >= @FROM)
                  AND (@TO IS NULL OR F.CREATED_DT < DATEADD(DAY, 1, @TO))
                ORDER BY F.CREATED_DT DESC, F.PREVIOUS_DOCUMENT_CODE",
                ("@SYS", (system ?? "").Trim()), ("@FROM", (object)from?.Date ?? DBNull.Value), ("@TO", (object)to?.Date ?? DBNull.Value))
            .Select(r => new NumberMapRow
            {
                OldCode = r["PREVIOUS_DOCUMENT_CODE"] as string,
                NewCode = r["DOCUMENT_CODE"] as string,
                Title = r["DOCUMENT_TRANSACTION_NAME"] as string,
                System = r["MGMT_SYSTEM"] as string,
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

        // ---- Document Category per system (P3, 2026-11-20) ----

        /// <summary>The system of every category (DOCUMENT_ID -> QMS / K3L / ENV ...).</summary>
        public static Dictionary<int, string> CategorySystems(DBContext db) =>
            OrgChangeService.Query(db, "SELECT DOCUMENT_ID, MGMT_SYSTEM FROM dbo.TB_M_DOCUMENT")
            .ToDictionary(r => Convert.ToInt32(r["DOCUMENT_ID"]), r => (r["MGMT_SYSTEM"] as string) ?? "QMS");

        /// <summary>The system of one category (QMS when unknown).</summary>
        public static string CategorySystem(DBContext db, int? documentId) =>
            documentId == null ? "QMS"
            : (OrgChangeService.Scalar(db, "SELECT MGMT_SYSTEM FROM dbo.TB_M_DOCUMENT WHERE DOCUMENT_ID = @I", ("@I", documentId.Value)) as string) ?? "QMS";

        /// <summary>
        /// File name (without extension) of a category's signing template in wwwroot/document/Template:
        /// QMS keeps its code (PRO.xlsx, as before P3); another system prefixes its own (K3L_PRO.xlsx),
        /// because a code may repeat across systems.
        /// </summary>
        public static string TemplateKey(string system, string code) =>
            string.IsNullOrWhiteSpace(system) || system == "QMS" ? code : system + "_" + code;

        /// <summary>A category as a list shows it: QMS as before, other systems with the system first (K3L · PRO).</summary>
        public static string CategoryLabel(string system, string text) =>
            string.IsNullOrWhiteSpace(system) || system == "QMS" ? text : system + " · " + text;

        public class ParentOption
        {
            public string id { get; set; }
            public string text { get; set; }
            public string name { get; set; }
            public int level { get; set; }
            public bool pending { get; set; }
        }

        /// <summary>
        /// Documents a new form of this system may hang under (P2, 2026-11-20): its Level 2-3 documents
        /// with an approved or published revision, or new ones still awaiting approval (revision 0), so a
        /// procedure and its forms can be prepared together. A revision in progress or rejected does not
        /// matter. Searched by number or name, top 50. sp_DocumentMaintenance_Insert checks the same.
        /// </summary>
        public static List<ParentOption> ParentDocuments(DBContext db, string system, string search) =>
            OrgChangeService.Query(db, @"
                SELECT TOP 50 D.DOCUMENT_CODE, D.DOCUMENT_TRANSACTION_NAME, D.LEVEL_CODE,
                       CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_R_DOCUMENT A WHERE A.DOCUMENT_CODE = D.DOCUMENT_CODE
                                         AND ISNULL(A.DELETE_FLAG, 0) = 0 AND A.STATUS IN ('1', '5')) THEN 0 ELSE 1 END AS PENDING
                FROM dbo.TB_R_DOCUMENT D
                WHERE ISNULL(D.DELETE_FLAG, 0) = 0 AND ISNULL(D.MGMT_SYSTEM, 'QMS') = @S AND D.LEVEL_CODE IN (2, 3)
                  AND D.REVISION = (SELECT MAX(X.REVISION) FROM dbo.TB_R_DOCUMENT X WHERE X.DOCUMENT_CODE = D.DOCUMENT_CODE AND ISNULL(X.DELETE_FLAG, 0) = 0)
                  AND dbo.fn_Document_IsParentable(D.DOCUMENT_CODE) = 1
                  AND (@Q = '' OR D.DOCUMENT_CODE LIKE '%' + @Q + '%' OR D.DOCUMENT_TRANSACTION_NAME LIKE '%' + @Q + '%')
                ORDER BY D.LEVEL_CODE, D.DOCUMENT_CODE",
                ("@S", string.IsNullOrWhiteSpace(system) ? "QMS" : system.Trim()), ("@Q", (search ?? "").Trim()))
            .Select(r => new ParentOption
            {
                id = r["DOCUMENT_CODE"] as string,
                text = r["DOCUMENT_CODE"] as string,
                name = r["DOCUMENT_TRANSACTION_NAME"] as string,
                level = Convert.ToInt32(r["LEVEL_CODE"]),
                pending = Convert.ToInt32(r["PENDING"]) == 1
            }).ToList();
    }
}
