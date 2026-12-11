using System.Text.RegularExpressions;
using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// Number formats (Document Numbering P9, 2026-11-26): the shape of a document number as a template
    /// of tokens and literal text (TB_M_NUMBER_FORMAT, SQL/DocumentNumbering_P9_NumberFormat_Migration.sql).
    /// The database builds numbers from it (fn_NumberFormat_Key / _Compose); this class lists, validates
    /// and saves formats. A management system picks one format per level in Number Format (with an
    /// effective date). The five former patterns are built-in formats with their old codes. A format that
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
            ("SYSTEM", "Number code of the management system", "K3L"),
            ("YEAR", "Year of the document date", DateTime.Today.Year.ToString()),
            ("YY", "Year of the document date, 2 digits", DateTime.Today.ToString("yy")),
            ("MONTH", "Month of the document date, 2 digits", DateTime.Today.ToString("MM")),
            ("PROCESS", "Process code, chosen per document", "PD"),
            ("DIVISION", "Division of the document", "QCD"),
            ("DEPARTMENT", "Department of the document", "PQA"),
            ("SECTION", "Section of the document", "01"),
            ("PARENT", "Category and number of the parent document (optional)", "PRO-001"),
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
            /// <summary>Where it is assigned now ("QMS L1", "K3L L2") and where a scheduled change puts it.</summary>
            public List<string> UsedBy { get; set; } = new List<string>();
            public List<string> ScheduledFor { get; set; } = new List<string>();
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
            MgmtSystemService.ApplyDuePatterns(db);
            var formats = OrgChangeService.Query(db, @"
                SELECT F.FORMAT_CODE, F.FORMAT_NAME, F.TEMPLATE, F.DESCRIPTION, F.LEVELS, F.IS_BUILTIN, F.IS_ACTIVE, F.SORT_NO,
                       ISNULL(F.CHANGED_BY, F.CREATED_BY) AS CHANGED_BY, ISNULL(F.CHANGED_DT, F.CREATED_DT) AS CHANGED_DT,
                       CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG G
                                         WHERE ',' + G.NEW_PATTERNS + ',' LIKE '%,' + F.FORMAT_CODE + ',%'
                                            OR ',' + G.OLD_PATTERNS + ',' LIKE '%,' + F.FORMAT_CODE + ',%') THEN 1 ELSE 0 END AS IN_LOG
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

            // where each one is used now (the system's effective format per level) and scheduled
            foreach (var s in MgmtSystemService.PatternRows(db))
            {
                for (int i = 0; i < 4; i++)
                {
                    var now = formats.FirstOrDefault(f => f.Code == s.Patterns[i]);
                    if (now != null) now.UsedBy.Add(s.Code + " L" + (i + 1));
                    string later = s.ScheduledPatterns != null && i < s.ScheduledPatterns.Length ? s.ScheduledPatterns[i] : null;
                    var next = formats.FirstOrDefault(f => f.Code == later);
                    if (next != null && later != s.Patterns[i]) next.ScheduledFor.Add(s.Code + " L" + (i + 1));
                }
            }
            foreach (var f in formats) f.Locked = f.Locked || f.BuiltIn || f.UsedBy.Count > 0 || f.ScheduledFor.Count > 0;
            return formats;
        }

        public static Format Get(DBContext db, string code) => List(db).FirstOrDefault(f => f.Code == code);

        /// <summary>
        /// Checks a template: one sequence ({SEQ} or {SEQ:n}, 1-6 digits), a {CATEGORY}, known tokens,
        /// plain separators, {PARENT} only for Level 4, and a number that fits 25 characters with the
        /// longest codes in use. Returns an error, or null.
        /// </summary>
        public static string Validate(DBContext db, string template, int[] levels)
        {
            template = (template ?? "").Trim();
            if (template.Length == 0) return "Enter the template.";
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
            if (matches.Count(m => m.Groups[1].Value == "SEQ") != 1) return "The template needs one running number: {SEQ} or {SEQ:4}.";
            if (!matches.Any(m => m.Groups[1].Value == "CATEGORY")) return "The template needs {CATEGORY}: numbers of different categories must not meet.";
            if (matches.Any(m => m.Groups[1].Value == "PARENT") && levels.Any(l => l != 4))
                return "{PARENT} is for Level 4 forms only (they are numbered under a Level 2-3 document).";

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
                    (SELECT MAX(LEN(NUMBER_CODE)) FROM dbo.TB_M_MGMT_SYSTEM) AS SY,
                    (SELECT MAX(LEN(DIVISION_CODE)) FROM dbo.TB_M_DIVISION WHERE ISNULL(DELETE_FLAG, 0) <> 2) AS DV,
                    (SELECT MAX(LEN(DEPARTMENT_CODE)) FROM dbo.TB_M_DEPARTMENT WHERE ISNULL(DELETE_FLAG, 0) <> 2) AS DP,
                    (SELECT MAX(LEN(SECTION_CODE)) FROM dbo.TB_M_SECTION WHERE ISNULL(DELETE_FLAG, 0) <> 2) AS SC").FirstOrDefault();
            string X(string col, int fallback) => new string('X', r?[col] is int n && n > 0 ? n : fallback);
            return new Dictionary<string, string>
            {
                ["COMPANY"] = X("CO", 4), ["PROCESS"] = X("PR", 2), ["CATEGORY"] = X("CA", 3), ["SYSTEM"] = X("SY", 3),
                ["DIVISION"] = X("DV", 3), ["DEPARTMENT"] = X("DP", 3), ["SECTION"] = X("SC", 2),
                ["YEAR"] = "2026", ["YY"] = "26", ["MONTH"] = "12",
                // the parent part: its category and the 3-digit number of the parent
                ["PARENT"] = X("CA", 3) + "-000"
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
                return code + (existing.BuiltIn ? " is built in" : " has been used")
                    + ": its template and levels stay, so numbers already given can be traced. Duplicate it to make a new format.";
            if (shapeChanges)
            {
                string error = Validate(db, template, levels);
                if (error != null) return error;
                string normalized = Regex.Replace(template, @"\{SEQ\}", "{SEQ:3}");
                var twin = List(db).FirstOrDefault(f => f.Code != code && Regex.Replace(f.Template, @"\{SEQ\}", "{SEQ:3}") == normalized);
                if (twin != null) return "Format " + twin.Code + " (" + twin.Name + ") already has this template.";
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
            if (!active && (f.UsedBy.Count > 0 || f.ScheduledFor.Count > 0))
                return code + " is in use (" + string.Join(", ", f.UsedBy.Concat(f.ScheduledFor)) + "): choose another format there first.";
            OrgChangeService.Execute(db, "UPDATE dbo.TB_M_NUMBER_FORMAT SET IS_ACTIVE = @A, CHANGED_BY = @U, CHANGED_DT = GETDATE() WHERE FORMAT_CODE = @C",
                ("@A", active), ("@U", user), ("@C", code));
            return null;
        }

        /// <summary>Deletes a format that was never assigned and is not built in.</summary>
        public static string Delete(DBContext db, string code)
        {
            var f = Get(db, code);
            if (f == null) return "Format " + code + " not found.";
            if (f.Locked) return code + (f.BuiltIn ? " is built in." : " has been used: deactivate it instead.");
            OrgChangeService.Execute(db, "DELETE FROM dbo.TB_M_NUMBER_FORMAT WHERE FORMAT_CODE = @C", ("@C", code));
            return null;
        }

        private static object Blank(string s) => string.IsNullOrWhiteSpace(s) ? DBNull.Value : s.Trim();
    }
}
