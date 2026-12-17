using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// The number format of each document level (Document Numbering > Number Format): TB_M_NUMBER_LEVEL
    /// holds the TB_M_NUMBER_FORMAT code of Level 1-4, TB_M_NUMBER_LEVEL_LOG every change with its reason
    /// and effective date. Until 2026-12-11 this was kept per management system; the DMS now has QMS only
    /// (SQL/QmsOnly_Migration.sql).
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
            /// <summary>P12 (2026-12-17): categories with their own format (category code -> format code).</summary>
            public Dictionary<string, string> CategoryFormats { get; set; } = new Dictionary<string, string>();
            /// <summary>P12: the documents of each category with documents (category code -> count).</summary>
            public Dictionary<string, int> CategoryDocuments { get; set; } = new Dictionary<string, int>();
        }

        /// <summary>The template of Level 1-4 (index 0-3): the New Document form asks the parts it uses ({PROCESS}).</summary>
        public static string[] Templates(DBContext db) =>
            OrgChangeService.Query(db, "SELECT dbo.fn_NumberFormat_Template(L.N) AS T FROM (VALUES (1), (2), (3), (4)) L (N) ORDER BY L.N")
                .Select(r => r["T"] as string).ToArray();

        /// <summary>P12: the template of each category with its own format (DOCUMENT_ID -> template), for the New Document form.</summary>
        public static Dictionary<string, string> CategoryTemplates(DBContext db) =>
            OrgChangeService.Query(db, @"SELECT CAST(M.DOCUMENT_ID AS VARCHAR(20)) AS ID,
                       dbo.fn_NumberFormat_TemplateFor(TRY_CAST(M.LEVEL AS INT), M.DOCUMENT_CODE) AS T
                FROM dbo.TB_M_DOCUMENT M JOIN dbo.TB_M_NUMBER_CATEGORY C ON C.DOCUMENT_CODE = M.DOCUMENT_CODE
                WHERE ISNULL(M.DELETE_FLAG, 0) = 0")
            .Where(r => r["T"] is string).ToDictionary(r => r["ID"] as string, r => r["T"] as string);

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
                ScheduledBy = next?["CHANGED_BY"] as string,
                CategoryFormats = OrgChangeService.Query(db, "SELECT DOCUMENT_CODE, FORMAT_CODE FROM dbo.TB_M_NUMBER_CATEGORY")
                    .ToDictionary(r => r["DOCUMENT_CODE"] as string, r => r["FORMAT_CODE"] as string, StringComparer.OrdinalIgnoreCase),
                CategoryDocuments = NumberCategoryService.Documents(db)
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
                if (string.IsNullOrEmpty(p)) p = null;
                // a level without a format (Unassign Format, 2026-12-17) may stay so while another level changes
                if (p == null && now.Formats[i] == null) { chosen[i] = null; continue; }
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

        /// <summary>
        /// The simple way (2026-12-14): give the levels a template directly. The format library is kept
        /// behind the scenes - a format with the same template is reused (activated when it was inactive,
        /// its levels widened when it was never used), otherwise a new one is made with a generated code -
        /// then Save above changes the levels with the same rules (effective date, reason, log).
        /// Returns an error, or null.
        /// </summary>
        public static string SaveTemplate(DBContext db, IList<int> levels, string template, string reason, string user, DateTime? effectiveDate)
        {
            int[] lv = (levels ?? new List<int>()).Where(l => l >= 1 && l <= 4).Distinct().OrderBy(l => l).ToArray();
            template = (template ?? "").Trim();
            if (lv.Length == 0) return "Choose at least one level.";
            string error = NumberFormatService.Validate(db, template, lv);
            if (error != null) return error;
            if ((reason ?? "").Trim().Length < 5) return "Give the reason for the change (e.g. the guideline and its revision).";
            var now = Get(db);
            if (now.ScheduledLogId != null)
                return "A change is already scheduled for " + now.ScheduledDate.Value.ToString("dd MMM yyyy")
                    + ". Cancel it first, then save the new one.";

            string Norm(string t) => System.Text.RegularExpressions.Regex.Replace(t ?? "", @"\{SEQ\}", "{SEQ:3}");
            var library = NumberFormatService.List(db);
            var twin = library.FirstOrDefault(f => Norm(f.Template) == Norm(template));
            string code;
            if (twin != null)
            {
                code = twin.Code;
                var missing = lv.Where(l => !twin.Levels.Contains(l)).ToArray();
                if (missing.Length > 0)
                {
                    if (twin.Locked)
                        return "Format " + twin.Code + " already has this template but is only for "
                            + string.Join(", ", twin.Levels.Select(l => "Level " + l))
                            + ". Change the template slightly (e.g. another separator) or ask the administrator to use Format Library.";
                    OrgChangeService.Execute(db, "UPDATE dbo.TB_M_NUMBER_FORMAT SET LEVELS = @L, CHANGED_BY = @U, CHANGED_DT = GETDATE() WHERE FORMAT_CODE = @C",
                        ("@L", string.Join(",", twin.Levels.Concat(lv).Distinct().OrderBy(l => l))), ("@U", user), ("@C", code));
                }
                if (!twin.Active)
                {
                    string e = NumberFormatService.SetActive(db, code, true, user);
                    if (e != null) return e;
                }
            }
            else
            {
                string stem = "L" + string.Join("", lv) + "_" + DateTime.Today.ToString("yyMMdd");
                code = stem;
                for (int n = 2; library.Any(f => f.Code == code); n++) code = stem + "_" + n;
                error = NumberFormatService.Save(db, new NumberFormatService.SaveModel
                {
                    IsNew = true,
                    Code = code,
                    Name = string.Join(", ", lv.Select(l => "Level " + l)) + " - " + DateTime.Today.ToString("dd MMM yyyy"),
                    Template = template,
                    Description = (reason ?? "").Trim().Length > 500 ? reason.Trim().Substring(0, 500) : (reason ?? "").Trim(),
                    Levels = lv.ToList()
                }, user);
                if (error != null) return error;
            }

            var formats = now.Formats.ToArray();
            foreach (int l in lv) formats[l - 1] = code;
            return Save(db, formats, reason, user, effectiveDate);
        }

        /// <summary>The company code the numbers start with (MSystem COMPANY_CODE; HMMI first), for the examples.</summary>
        public static string CompanyCode(DBContext db) =>
            (OrgChangeService.Scalar(db, @"SELECT TOP 1 SYSTEM_CODE FROM dbo.TB_M_SYSTEM WHERE SYSTEM_TYPE = 'COMPANY_CODE'
                ORDER BY CASE WHEN SYSTEM_CODE = 'HMMI' THEN 0 ELSE 1 END, SYSTEM_CODE") as string) ?? "HMMI";

        /// <summary>
        /// Releases the format of a level (2026-12-17), so the format can be deleted from the Library and
        /// another one assigned later with Change Format. Only while the level has no documents and no
        /// change is scheduled; logged with its reason. Until a format is assigned again the level gives
        /// no number (sp_generate_doc_no). Returns an error, or null.
        /// </summary>
        public static string Unassign(DBContext db, int level, string reason, string user)
        {
            reason = (reason ?? "").Trim();
            if (level < 1 || level > 4) return "Choose a level from 1 to 4.";
            if (reason.Length < 5) return "Give the reason for the change.";
            if (reason.Length > 500) reason = reason.Substring(0, 500);
            var now = Get(db);
            if (now.ScheduledLogId != null)
                return "A change is already scheduled for " + now.ScheduledDate.Value.ToString("dd MMM yyyy") + ". Cancel it first.";
            if (now.Formats[level - 1] == null) return "Level " + level + " has no format assigned.";
            if (now.LevelDocuments[level - 1] > 0)
                return "Level " + level + " has " + now.LevelDocuments[level - 1] + " document(s): its format stays so their numbers can be traced. Use Change Format to give it another one.";

            var chosen = now.Formats.ToArray();
            chosen[level - 1] = null;
            OrgChangeService.Execute(db, @"
                UPDATE dbo.TB_M_NUMBER_LEVEL SET FORMAT_CODE = NULL, CHANGED_BY = @U, CHANGED_DT = GETDATE() WHERE LEVEL_CODE = @L;
                INSERT INTO dbo.TB_M_NUMBER_LEVEL_LOG (OLD_FORMATS, NEW_FORMATS, REASON, DOCUMENTS, CHANGED_BY, CHANGED_DT, EFFECTIVE_DATE, STATUS)
                VALUES (@OLD, @NEW, @R, @D, @U, GETDATE(), CAST(GETDATE() AS DATE), 'APPLIED');",
                ("@L", level), ("@OLD", string.Join(",", now.Formats)), ("@NEW", string.Join(",", chosen)),
                ("@R", reason), ("@D", now.Documents), ("@U", user));
            return null;
        }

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
    }
}
