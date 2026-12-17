using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// P12 (2026-12-17): a document category may have its own number format, when the QMS numbering guideline
    /// numbers it differently from the rest of its level (QAD/ACU-QPA-03/004 Rev. 1: Level 2 Prosedur
    /// HMMI/PRO/PR/001, Level 2 SIPOCORR HMMI/SPR/001). TB_M_NUMBER_CATEGORY holds the exceptions only;
    /// a category without a row follows its level (NumberLevelService). dbo.fn_NumberCategory_Format is the
    /// same rule in SQL. Every assign / release is logged in TB_M_NUMBER_CATEGORY_LOG with its reason.
    /// Takes effect at once (no start date): numbers already given stay as they are.
    /// </summary>
    public static class NumberCategoryService
    {
        /// <summary>The documents of each category that has any (category code -> count).</summary>
        public static Dictionary<string, int> Documents(DBContext db) =>
            OrgChangeService.Query(db, @"
                SELECT M.DOCUMENT_CODE, COUNT(DISTINCT D.DOCUMENT_CODE) AS N
                FROM dbo.TB_R_DOCUMENT D JOIN dbo.TB_M_DOCUMENT M ON M.DOCUMENT_ID = D.DOCUMENT_ID
                WHERE ISNULL(D.DELETE_FLAG, 0) = 0
                GROUP BY M.DOCUMENT_CODE")
            .GroupBy(r => r["DOCUMENT_CODE"] as string ?? "", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(r => Convert.ToInt32(r["N"])), StringComparer.OrdinalIgnoreCase);

        /// <summary>The level of an active category (1-4), or 0.</summary>
        static int LevelOf(DBContext db, string category) =>
            OrgChangeService.Scalar(db, @"SELECT TOP 1 TRY_CAST(LEVEL AS INT) FROM dbo.TB_M_DOCUMENT
                WHERE DOCUMENT_CODE = @C AND ISNULL(DELETE_FLAG, 0) = 0", ("@C", category)) is int l ? l : 0;

        /// <summary>
        /// Gives a category its own format (formatCode), or sends it back to its level's (formatCode empty).
        /// Returns an error, or null.
        /// </summary>
        public static string Save(DBContext db, string category, string formatCode, string reason, string user)
        {
            category = (category ?? "").Trim().ToUpperInvariant();
            formatCode = string.IsNullOrWhiteSpace(formatCode) ? null : formatCode.Trim().ToUpperInvariant();
            reason = (reason ?? "").Trim();
            if (reason.Length < 5) return "Give the reason for the change (e.g. the guideline and its revision).";
            if (reason.Length > 500) reason = reason.Substring(0, 500);
            int level = LevelOf(db, category);
            if (level < 1 || level > 4) return "Document category " + category + " is not active in Level 1-4.";

            var levels = NumberLevelService.Get(db);
            levels.CategoryFormats.TryGetValue(category, out string old);
            if (formatCode == old) return formatCode == null ? category + " already follows the format of Level " + level + "." : "This is already the format of " + category + ".";
            if (formatCode != null)
            {
                var f = NumberFormatService.List(db).FirstOrDefault(x => x.Code == formatCode);
                if (f == null) return "Format " + formatCode + " is not in the Library.";
                if (!f.Active) return "Format " + formatCode + " is inactive.";
                if (!f.Levels.Contains(level)) return "Format " + formatCode + " is not for Level " + level + ": tick Level " + level + " in the Library first.";
                // the same as the level's: no exception needed
                if (formatCode == levels.Formats[level - 1])
                    return formatCode + " is already the format of Level " + level + ". Use Unassign Format on its row instead.";
            }
            levels.CategoryDocuments.TryGetValue(category, out int docs);
            OrgChangeService.Execute(db, (formatCode == null
                ? "DELETE FROM dbo.TB_M_NUMBER_CATEGORY WHERE DOCUMENT_CODE = @C;"
                : @"MERGE dbo.TB_M_NUMBER_CATEGORY AS T USING (SELECT @C AS DOCUMENT_CODE) AS S ON T.DOCUMENT_CODE = S.DOCUMENT_CODE
                    WHEN MATCHED THEN UPDATE SET FORMAT_CODE = @F, CHANGED_BY = @U, CHANGED_DT = GETDATE()
                    WHEN NOT MATCHED THEN INSERT (DOCUMENT_CODE, FORMAT_CODE, CHANGED_BY, CHANGED_DT) VALUES (@C, @F, @U, GETDATE());") + @"
                INSERT INTO dbo.TB_M_NUMBER_CATEGORY_LOG (DOCUMENT_CODE, OLD_FORMAT, NEW_FORMAT, REASON, DOCUMENTS, CHANGED_BY, CHANGED_DT)
                VALUES (@C, @OLD, @F, @R, @D, @U, GETDATE());",
                ("@C", category), ("@F", formatCode), ("@OLD", old), ("@R", reason), ("@D", docs), ("@U", user));
            return null;
        }

        /// <summary>The changes of one category's format, newest first.</summary>
        public static List<Dictionary<string, object>> Log(DBContext db, string category) =>
            OrgChangeService.Query(db, @"
                SELECT G.LOG_ID, G.DOCUMENT_CODE, G.OLD_FORMAT, G.NEW_FORMAT, G.REASON, G.DOCUMENTS, G.CHANGED_DT,
                       ISNULL(U.FULL_NAME, G.CHANGED_BY) AS CHANGED_BY_NAME
                FROM dbo.TB_M_NUMBER_CATEGORY_LOG G LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = G.CHANGED_BY
                WHERE G.DOCUMENT_CODE = @C ORDER BY G.LOG_ID DESC", ("@C", (category ?? "").Trim()));
    }
}
