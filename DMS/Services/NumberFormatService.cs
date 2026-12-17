using System.Text.RegularExpressions;
using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// Number formats (Document Numbering P9, 2026-11-26): the shape of a document number as a template
    /// of tokens and literal text (TB_M_NUMBER_FORMAT, SQL/DocumentNumbering_P9_NumberFormat_Migration.sql).
    /// The database builds numbers from it (fn_NumberFormat_Key / _Compose); this class lists, validates
    /// and saves formats. Each document level has one format, chosen in Number Format (with an
    /// effective date). The former patterns are built-in formats with their old codes. A format that
    /// was ever assigned keeps its template for good - make a new format instead - so every number
    /// already given can still be traced to the format that made it.
    /// </summary>
    public static class NumberFormatService
    {
        /// <summary>The tokens a template may use, with what they stand for and a sample value.</summary>
        public static readonly (string Token, string Meaning, string Sample)[] Tokens =
        {
            ("COMPANY", "Company code (System Master)", "HMMI"),
            ("CATEGORY", "Document category", "SOP"),
            ("YEAR", "Year of the document date", DateTime.Today.Year.ToString()),
            ("YY", "Year of the document date, 2 digits", DateTime.Today.ToString("yy")),
            ("MONTH", "Month of the document date, 2 digits", DateTime.Today.ToString("MM")),
            ("PROCESS", "Process code, chosen per document", "PD"),
            ("DIVISION", "Division of the document", "QCD"),
            ("DEPARTMENT", "Department of the document", "PQA"),
            ("SECTION", "Section of the document", "01"),
            ("SEQ", "Running number; {SEQ:4} = 4 digits (default 3)", "001")
        };

        private static readonly Regex CodePattern = new Regex("^[A-Z0-9_]{2,20}$");
        private static readonly Regex TokenPattern = new Regex(@"\{([A-Z]+)(?::(\d+))?\}");
        // literal text between tokens: letters, digits and a few separators, no spaces
        private static readonly Regex LiteralPattern = new Regex(@"^[A-Za-z0-9/\-._]*$");

        public class Format
        {
            public string Code { get; set; }
            public string Name { get; set; }
            public string Template { get; set; }
            public string Description { get; set; }
            public int[] Levels { get; set; }
            public bool BuiltIn { get; set; }
            public bool Active { get; set; }
            public int SortNo { get; set; }
            /// <summary>Where it is assigned now ("Level 1") and where a scheduled change puts it.</summary>
            public List<string> UsedBy { get; set; } = new List<string>();
            public List<string> ScheduledFor { get; set; } = new List<string>();
            /// <summary>P12: the categories that have it as their own format ("SPR"), with each one's level.</summary>
            public List<string> UsedByCategories { get; set; } = new List<string>();
            public List<int> CategoryLevels { get; set; } = new List<int>();
            /// <summary>Everything that uses it now or later, for the messages ("Level 2, SPR").</summary>
            public IEnumerable<string> InUse => UsedBy.Concat(ScheduledFor).Concat(UsedByCategories);
            /// <summary>Ever assigned (now, scheduled or in the pattern log): its template and levels stay.</summary>
            public bool Locked { get; set; }
            public string ChangedBy { get; set; }
            public DateTime? ChangedDt { get; set; }
        }

        private static int[] ParseLevels(string csv) =>
            (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => int.TryParse(x, out int l) ? l : 0).Where(l => l >= 1 && l <= 4).Distinct().OrderBy(l => l).ToArray();

        public static List<Format> List(DBContext db)
        {
            NumberLevelService.ApplyDue(db);
            var formats = OrgChangeService.Query(db, @"
                SELECT F.FORMAT_CODE, F.FORMAT_NAME, F.TEMPLATE, F.DESCRIPTION, F.LEVELS, F.IS_BUILTIN, F.IS_ACTIVE, F.SORT_NO,
                       ISNULL(F.CHANGED_BY, F.CREATED_BY) AS CHANGED_BY, ISNULL(F.CHANGED_DT, F.CREATED_DT) AS CHANGED_DT,
                       CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_M_NUMBER_LEVEL_LOG G
                                         WHERE ',' + G.NEW_FORMATS + ',' LIKE '%,' + F.FORMAT_CODE + ',%'
                                            OR ',' + G.OLD_FORMATS + ',' LIKE '%,' + F.FORMAT_CODE + ',%')
                                 OR EXISTS (SELECT 1 FROM dbo.TB_M_NUMBER_CATEGORY_LOG C
                                            WHERE C.NEW_FORMAT = F.FORMAT_CODE OR C.OLD_FORMAT = F.FORMAT_CODE) THEN 1 ELSE 0 END AS IN_LOG
                FROM dbo.TB_M_NUMBER_FORMAT F
                ORDER BY F.IS_BUILTIN DESC, F.SORT_NO, F.FORMAT_CODE")
                .Select(r => new Format
                {
                    Code = r["FORMAT_CODE"] as string,
                    Name = r["FORMAT_NAME"] as string,
                    Template = r["TEMPLATE"] as string,
                    Description = r["DESCRIPTION"] as string,
                    Levels = ParseLevels(r["LEVELS"] as string),
                    BuiltIn = Convert.ToBoolean(r["IS_BUILTIN"]),
                    Active = Convert.ToBoolean(r["IS_ACTIVE"]),
                    SortNo = Convert.ToInt32(r["SORT_NO"]),
                    ChangedBy = r["CHANGED_BY"] as string,
                    ChangedDt = r["CHANGED_DT"] as DateTime?,
                    Locked = Convert.ToInt32(r["IN_LOG"]) == 1
                }).ToList();

            // where each one is used now and where a scheduled change puts it
            var levels = NumberLevelService.Get(db);
            for (int i = 0; i < 4; i++)
            {
                formats.FirstOrDefault(f => f.Code == levels.Formats[i])?.UsedBy.Add("Level " + (i + 1));
                string later = levels.ScheduledFormats != null && i < levels.ScheduledFormats.Length ? levels.ScheduledFormats[i] : null;
                if (later != levels.Formats[i]) formats.FirstOrDefault(f => f.Code == later)?.ScheduledFor.Add("Level " + (i + 1));
            }
            // Locked (2026-12-16) = numbers were really issued with it, not just "built in" or "assigned to a level":
            // a format in use is locked once its levels hold documents, one in the change log once any document
            // exists, and one waiting for its start date always (the schedule still needs it). On a clean system
            // nothing has been issued, so even the built-in formats can still be changed or deleted.
            // P12: the categories with their own format, and their level
            var categoryLevel = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < 4; i++)
                foreach (var c in (levels.LevelCategories[i] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    categoryLevel[c] = i + 1;
            foreach (var kv in levels.CategoryFormats)
            {
                var f = formats.FirstOrDefault(x => x.Code == kv.Value);
                if (f == null) continue;
                f.UsedByCategories.Add(kv.Key);
                f.CategoryLevels.Add(categoryLevel.TryGetValue(kv.Key, out int cl) ? cl : 0);
            }
            foreach (var f in formats)
            {
                bool inLog = f.Locked;
                int docsOnItsLevels = f.UsedBy.Sum(u => levels.LevelDocuments[int.Parse(u.Substring(6)) - 1])
                    + f.UsedByCategories.Sum(c => levels.CategoryDocuments.TryGetValue(c, out int n) ? n : 0);
                f.Locked = f.ScheduledFor.Count > 0 || docsOnItsLevels > 0 || (inLog && levels.Documents > 0);
            }
            // the order sorts itself (2026-12-17, the Order field is gone from the form):
            // the formats the levels use first, then the active ones, then by name
            return formats
                .OrderByDescending(f => f.InUse.Any())
                .ThenByDescending(f => f.Active)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static Format Get(DBContext db, string code) => List(db).FirstOrDefault(f => f.Code == code);

        /// <summary>
        /// Checks a template: one sequence ({SEQ} or {SEQ:n}, 1-6 digits), a {CATEGORY}, known tokens,
        /// plain separators, and a number that fits 25 characters with the
        /// longest codes in use. Returns an error, or null.
        /// </summary>
        public static string Validate(DBContext db, string template, int[] levels)
        {
            template = (template ?? "").Trim();
            if (template.Length == 0) return "Add the parts of the number (at least Kode Dokumen and Nomor Urut Dokumen).";
            if (template.Length > 200) return "The template is too long.";
            if (levels == null || levels.Length == 0) return "Choose at least one level.";

            var known = Tokens.Select(t => t.Token).ToHashSet();
            var matches = TokenPattern.Matches(template).Cast<Match>().ToList();
            foreach (var m in matches)
            {
                string token = m.Groups[1].Value;
                if (!known.Contains(token)) return "Unknown token {" + token + "}.";
                if (m.Groups[2].Success && token != "SEQ") return "{" + token + "} takes no ':' option.";
                if (token == "SEQ" && m.Groups[2].Success && (!int.TryParse(m.Groups[2].Value, out int w) || w < 1 || w > 6))
                    return "{SEQ:n}: n is the number of digits, 1 to 6.";
            }
            if (matches.GroupBy(m => m.Groups[1].Value).Any(g => g.Count() > 1))
                return "Each token may appear once.";
            // the two parts every number of the QMS guideline QAD/ACU-QPA-03/004 has (2026-12-17: checked here, removable in the builder)
            if (!matches.Any(m => m.Groups[1].Value == "CATEGORY"))
                return "Add Kode Dokumen (Document Code): without it numbers of different document types would be the same.";
            if (matches.Count(m => m.Groups[1].Value == "SEQ") != 1)
                return "Add Nomor Urut Dokumen (Running Number): without it every document would get the same number.";

            string literal = TokenPattern.Replace(template, "|");
            if (literal.Contains('{') || literal.Contains('}')) return "A '{' or '}' outside a token - check the spelling of the tokens.";
            if (!literal.Split('|').All(p => LiteralPattern.IsMatch(p)))
                return "Text between tokens may only hold letters, digits and / - . _ (no spaces).";
            // two tokens glued without a separator are fine for {YY}{SEQ}, but not for two codes
            if (Regex.IsMatch(template, @"\}\{(?!SEQ)") && !Regex.IsMatch(template, @"\{(YY|YEAR|MONTH)\}\{")) return "Put a separator between two codes (e.g. {DEPARTMENT}-{SECTION}).";

            string longest = Render(template, LongestParts(db), 1);
            if (longest.Length > 25)
                return "With the longest codes in use the number would be " + longest + " (" + longest.Length + " characters); a document number holds 25.";
            return null;
        }

        /// <summary>The longest code in use per token, to check the length of a number.</summary>
        private static Dictionary<string, string> LongestParts(DBContext db)
        {
            var r = OrgChangeService.Query(db, @"SELECT
                    (SELECT MAX(LEN(SYSTEM_CODE)) FROM dbo.TB_M_SYSTEM WHERE SYSTEM_TYPE = 'COMPANY_CODE') AS CO,
                    (SELECT MAX(LEN(SYSTEM_CODE)) FROM dbo.TB_M_SYSTEM WHERE SYSTEM_TYPE = 'PROCESS_CODE') AS PR,
                    (SELECT MAX(LEN(DOCUMENT_CODE)) FROM dbo.TB_M_DOCUMENT WHERE ISNULL(DELETE_FLAG, 0) <> 2) AS CA,
                    (SELECT MAX(LEN(DIVISION_CODE)) FROM dbo.TB_M_DIVISION WHERE ISNULL(DELETE_FLAG, 0) <> 2) AS DV,
                    (SELECT MAX(LEN(DEPARTMENT_CODE)) FROM dbo.TB_M_DEPARTMENT WHERE ISNULL(DELETE_FLAG, 0) <> 2) AS DP,
                    (SELECT MAX(LEN(SECTION_CODE)) FROM dbo.TB_M_SECTION WHERE ISNULL(DELETE_FLAG, 0) <> 2) AS SC").FirstOrDefault();
            string X(string col, int fallback) => new string('X', r?[col] is int n && n > 0 ? n : fallback);
            return new Dictionary<string, string>
            {
                ["COMPANY"] = X("CO", 4), ["PROCESS"] = X("PR", 2), ["CATEGORY"] = X("CA", 3),
                ["DIVISION"] = X("DV", 3), ["DEPARTMENT"] = X("DP", 3), ["SECTION"] = X("SC", 2),
                ["YEAR"] = "2026", ["YY"] = "26", ["MONTH"] = "12"
            };
        }

        /// <summary>A number from a template and values per token (the same rules as fn_NumberFormat_Key/_Compose).</summary>
        public static string Render(string template, IDictionary<string, string> parts, int seq) =>
            TokenPattern.Replace(template ?? "", m =>
            {
                string token = m.Groups[1].Value;
                if (token == "SEQ")
                {
                    int width = m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out int w) ? w : 3;
                    return seq.ToString().PadLeft(width, '0');
                }
                return parts.TryGetValue(token, out string v) ? v : m.Value;
            });

        public class SaveModel
        {
            public bool IsNew { get; set; }
            public string Code { get; set; }
            public string Name { get; set; }
            public string Template { get; set; }
            public string Description { get; set; }
            public List<int> Levels { get; set; } = new List<int>();
            public int SortNo { get; set; } = 100;
        }

        /// <summary>Creates or edits a format. A locked one (built-in or ever assigned) keeps its template
        /// and levels; only its name, description and order change. Returns an error, or null.</summary>
        public static string Save(DBContext db, SaveModel m, string user)
        {
            string code = (m.Code ?? "").Trim().ToUpperInvariant();
            string name = (m.Name ?? "").Trim();
            string template = (m.Template ?? "").Trim();
            int[] levels = (m.Levels ?? new List<int>()).Where(l => l >= 1 && l <= 4).Distinct().OrderBy(l => l).ToArray();
            if (!CodePattern.IsMatch(code)) return "Code: 2-20 capital letters, digits or _.";
            if (name.Length == 0) return "Name is required.";
            if (name.Length > 100) return "Name: 100 characters at most.";

            var existing = List(db).FirstOrDefault(f => f.Code == code);
            if (m.IsNew && existing != null) return "Code " + code + " already exists.";
            if (!m.IsNew && existing == null) return "Format " + code + " not found.";

            bool shapeChanges = m.IsNew || existing.Template != template || !existing.Levels.SequenceEqual(levels);
            if (!m.IsNew && existing.Locked && shapeChanges)
                return code + " has been used for numbers already given (or is scheduled): its template and levels stay, so those numbers can be traced. Duplicate it to make a new format.";
            if (!m.IsNew && (existing.UsedBy.Concat(existing.ScheduledFor).Any(u => !levels.Contains(int.Parse(u.Substring(6))))
                             || existing.CategoryLevels.Any(l => l > 0 && !levels.Contains(l))))
                return code + " is in use (" + string.Join(", ", existing.InUse) + "): keep those levels ticked.";
            if (shapeChanges)
            {
                string error = Validate(db, template, levels);
                if (error != null) return error;
                // two formats may share a template (2026-12-17), e.g. "Level 1 Pedoman" and "Level 2 SIPOCORR" are both
                // HMMI/xxx/001: the counters go by the number's prefix (with the document code), so they never meet

            }

            string csv = string.Join(",", levels);
            if (m.IsNew)
                OrgChangeService.Execute(db, @"INSERT INTO dbo.TB_M_NUMBER_FORMAT
                    (FORMAT_CODE, FORMAT_NAME, TEMPLATE, DESCRIPTION, LEVELS, IS_BUILTIN, IS_ACTIVE, SORT_NO, CREATED_BY, CREATED_DT)
                    VALUES (@C, @N, @T, @D, @L, 0, 1, @S, @U, GETDATE())",
                    ("@C", code), ("@N", name), ("@T", template), ("@D", Blank(m.Description)), ("@L", csv), ("@S", m.SortNo), ("@U", user));
            else
                OrgChangeService.Execute(db, @"UPDATE dbo.TB_M_NUMBER_FORMAT SET FORMAT_NAME = @N, DESCRIPTION = @D, SORT_NO = @S,
                        TEMPLATE = CASE WHEN @LOCK = 1 THEN TEMPLATE ELSE @T END, LEVELS = CASE WHEN @LOCK = 1 THEN LEVELS ELSE @L END,
                        CHANGED_BY = @U, CHANGED_DT = GETDATE()
                    WHERE FORMAT_CODE = @C",
                    ("@C", code), ("@N", name), ("@T", template), ("@D", Blank(m.Description)), ("@L", csv), ("@S", m.SortNo),
                    ("@LOCK", existing.Locked ? 1 : 0), ("@U", user));
            return null;
        }

        /// <summary>Deactivate (no longer offered) or activate a format. One in use now or scheduled stays active.</summary>
        public static string SetActive(DBContext db, string code, bool active, string user)
        {
            var f = Get(db, code);
            if (f == null) return "Format " + code + " not found.";
            if (!active && f.InUse.Any())
                return code + " is in use (" + string.Join(", ", f.InUse) + "): choose another format there first.";
            OrgChangeService.Execute(db, "UPDATE dbo.TB_M_NUMBER_FORMAT SET IS_ACTIVE = @A, CHANGED_BY = @U, CHANGED_DT = GETDATE() WHERE FORMAT_CODE = @C",
                ("@A", active), ("@U", user), ("@C", code));
            return null;
        }

        /// <summary>Deletes a format no level uses or waits for and no issued number depends on (built-in ones too,
        /// once nothing has been issued). Re-running the seed script puts a built-in format back.</summary>
        public static string Delete(DBContext db, string code)
        {
            var f = Get(db, code);
            if (f == null) return "Format " + code + " not found.";
            if (f.InUse.Any())
                return code + " is in use (" + string.Join(", ", f.InUse) + "): choose another format there first.";
            if (f.Locked) return code + " has been used for numbers already given: deactivate it instead.";
            OrgChangeService.Execute(db, "DELETE FROM dbo.TB_M_NUMBER_FORMAT WHERE FORMAT_CODE = @C", ("@C", code));
            return null;
        }

        private static object Blank(string s) => string.IsNullOrWhiteSpace(s) ? DBNull.Value : s.Trim();
    }
}
