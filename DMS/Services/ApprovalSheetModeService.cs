using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// How the approval sheet (Lembar Pengesahan) of a Document Category is printed (Hendra 2026-12-15,
    /// SQL/DocumentCategoryApprovalSheet_20261215.sql, TB_M_DOCUMENT.APPROVAL_SHEET_MODE):
    ///   SHEET - the template has its own approval sheet (PDM, PRO): that sheet of the template is
    ///           printed (TemplateAutoMarkService.InsertApprovalSheet); the file's boxes are not read;
    ///   FORM  - the signature boxes are part of the form: found in the file, else Save is refused;
    ///   NONE  - no signature: printed as it is.
    /// Kept out of the DocumentMaster model on purpose: several SPs read that model through
    /// FromSqlRaw and would all have to return the column.
    /// </summary>
    public static class ApprovalSheetModeService
    {
        public const string Sheet = "SHEET";
        public const string Form = "FORM";
        public const string None = "NONE";

        static readonly string[] Valid = { Sheet, Form, None };

        /// <summary>The level whose categories are unsigned by default (Checksheet / Form).</summary>
        public const int UnsignedLevel = 4;

        public static string Normalize(string mode)
        {
            string m = (mode ?? "").Trim().ToUpperInvariant();
            return Valid.Contains(m) ? m : null;
        }

        /// <summary>The mode of a category; not set = NONE for Level 4, else FORM.</summary>
        public static string Get(DBContext db, int? documentId)
        {
            if (documentId == null) return Form;
            var row = Rows(db, "DOCUMENT_ID = @id", ("@id", documentId.Value)).FirstOrDefault();
            if (row == null) return Form;
            return ModeOf(row);
        }

        static string ModeOf(Dictionary<string, object> row) =>
            Normalize(row.TryGetValue("APPROVAL_SHEET_MODE", out object m) ? m as string : null)
            ?? (row["LEVEL"] is int level && level == UnsignedLevel ? None : Form);

        // A database without the column yet (SQL/DocumentCategoryApprovalSheet_20261215.sql not run):
        // the old rule (Level 4 unsigned, else FORM) instead of an error.
        static List<Dictionary<string, object>> Rows(DBContext db, string where, params (string, object)[] parameters)
        {
            try
            {
                return OrgChangeService.Query(db, "SELECT DOCUMENT_ID, APPROVAL_SHEET_MODE, [LEVEL] FROM dbo.TB_M_DOCUMENT WHERE " + where, parameters);
            }
            catch (Microsoft.Data.SqlClient.SqlException)
            {
                return OrgChangeService.Query(db, "SELECT DOCUMENT_ID, [LEVEL] FROM dbo.TB_M_DOCUMENT WHERE " + where, parameters);
            }
        }

        /// <summary>The categories with mode NONE (approved without signature dialogs in the form).</summary>
        public static List<int> UnsignedIds(DBContext db) =>
            Rows(db, "ISNULL(DELETE_FLAG, 0) <> 2")
                .Where(r => ModeOf(r) == None)
                .Select(r => Convert.ToInt32(r["DOCUMENT_ID"]))
                .ToList();

        public static void Set(DBContext db, int documentId, string mode, string user)
        {
            try
            {
                OrgChangeService.Execute(db,
                    "UPDATE dbo.TB_M_DOCUMENT SET APPROVAL_SHEET_MODE = @m, CHANGED_BY = @u, CHANGED_DT = GETDATE() WHERE DOCUMENT_ID = @id",
                    ("@m", (object)Normalize(mode) ?? DBNull.Value), ("@u", user), ("@id", documentId));
            }
            catch (Microsoft.Data.SqlClient.SqlException)
            {
                // the column is not there yet (migration not run): the category is still saved
            }
        }

        /// <summary>The id of the active category with this code (after a new category is saved).</summary>
        public static int? IdOfCode(DBContext db, string code) =>
            OrgChangeService.Query(db,
                "SELECT TOP 1 DOCUMENT_ID FROM dbo.TB_M_DOCUMENT WHERE DOCUMENT_CODE = @c AND ISNULL(DELETE_FLAG, 0) = 0 ORDER BY DOCUMENT_ID DESC",
                ("@c", code ?? "")).FirstOrDefault()?["DOCUMENT_ID"] as int?;
    }
}
