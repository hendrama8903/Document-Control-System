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
            /// <summary>Number pattern of Level 1-4 (index 0-3): COMPANY_YEAR, COMPANY_PROCESS,
            /// COMPANY_SYSTEM, DEPARTMENT or PARENT (P2, 2026-11-20; dbo.fn_MgmtSystem_NumberPattern).</summary>
            public string[] Patterns { get; set; }
        }

        // the effective pattern per level, defaults included, as the generator uses it
        private const string PatternColumns = @"
                       dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 1) AS P1, dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 2) AS P2,
                       dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 3) AS P3, dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 4) AS P4";

        private static Option ToOption(Dictionary<string, object> r) => new Option
        {
            Code = r["MGMT_SYSTEM_CODE"] as string,
            Name = r["MGMT_SYSTEM_NAME"] as string,
            NumberCode = r["NUMBER_CODE"] as string,
            Patterns = new[] { r["P1"] as string, r["P2"] as string, r["P3"] as string, r["P4"] as string }
        };

        /// <summary>Active systems the user may create documents in, QMS first.</summary>
        public static List<Option> CreatableSystems(DBContext db, string username) =>
            OrgChangeService.Query(db, @"
                SELECT S.MGMT_SYSTEM_CODE, S.MGMT_SYSTEM_NAME, S.NUMBER_CODE," + PatternColumns + @"
                FROM dbo.TB_M_MGMT_SYSTEM S
                WHERE S.IS_ACTIVE = 1
                  AND (NOT EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM_USER U WHERE U.MGMT_SYSTEM_CODE = S.MGMT_SYSTEM_CODE AND U.USER_ROLE = 'CREATOR')
                       OR EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM_USER U WHERE U.MGMT_SYSTEM_CODE = S.MGMT_SYSTEM_CODE AND U.USER_ROLE = 'CREATOR' AND U.USERNAME = @U))
                ORDER BY S.SORT_NO, S.MGMT_SYSTEM_CODE", ("@U", username))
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
