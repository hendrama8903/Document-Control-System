using System.Text.RegularExpressions;
using DMS.Common.Controllers;
using DMS.Models;
using DMS.Services;
using Microsoft.AspNetCore.Mvc;

namespace DMS.Controllers
{
    /// <summary>
    /// Master Data > Management System (IMS tahap 1, 2026-11-19): QMS, K3L, SMK3, EMS ...
    /// Each system has a number code, an active flag (archived = no new documents), its creators
    /// (none = everyone) and its Document Control. Its number pattern per level is shown here
    /// read-only and set in Document Numbering (MSequenceController, P5 2026-11-21). Tables:
    /// TB_M_MGMT_SYSTEM / TB_M_MGMT_SYSTEM_USER (SQL/ManagementSystem_Migration.sql).
    /// </summary>
    public class ManagementSystemController : BaseController
    {
        private const string MenuUrl = "/ManagementSystem/Index";
        public const string FunctionAdd = "MGMTSYSTEM-ADD";
        public const string FunctionEdit = "MGMTSYSTEM-EDIT";
        // Deactivate / Activate and Delete (an unused system), like the other master pages (2026-11-21)
        public const string FunctionDelete = "MGMTSYSTEM-DELETE";
        // Document Control per system (IMS tahap 2) is switched off for now: every registered document,
        // K3L and ENV included, is controlled by QMS Document Control (Hendra 2026-11-25). The form hides
        // the list and Save leaves the CONTROLLER rows alone; set true to bring it back.
        public const bool DocumentControlPerSystem = false;
        private static readonly Regex CodePattern = new Regex("^[A-Z0-9]{2,10}$");


        private readonly DBContext db;

        public ManagementSystemController(DBContext db)
        {
            this.db = db;
        }

        public IActionResult Index()
        {
            if (GetLoginUsername() == null) return Redirect("/Auth/Login");
            if (!HasMenuAccess(MenuUrl))
            {
                Response.StatusCode = 403;
                return View("Error403");
            }
            ViewData["Add"] = HasFunction(FunctionAdd);
            ViewData["Edit"] = HasFunction(FunctionEdit);
            ViewData["Delete"] = HasFunction(FunctionDelete);
            ViewData["ControlPerSystem"] = DocumentControlPerSystem;
            ViewData["Title"] = "Management System";
            return View();
        }

        private bool HasFunction(string id) => (HttpContext.Session.GetString("functionList") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(id);

        private JsonResult DenyWithoutMenu() =>
            GetLoginUsername() == null ? Json(new { status = false, message = "Session expired. Please log in again." })
            : !HasMenuAccess(MenuUrl) ? Json(new { status = false, message = "You are not authorized to use this feature." })
            : null;

        private JsonResult Fail(string message) => Json(new { status = false, message });

        [HttpPost]
        public JsonResult Search()
        {
            JsonResult denied = DenyWithoutMenu();
            if (denied != null) return denied;

            var users = OrgChangeService.Query(db, @"
                SELECT SU.MGMT_SYSTEM_CODE, SU.USER_ROLE, SU.USERNAME, ISNULL(U.FULL_NAME, SU.USERNAME) AS FULL_NAME
                FROM dbo.TB_M_MGMT_SYSTEM_USER SU LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = SU.USERNAME
                ORDER BY FULL_NAME");
            object People(string code, string role) => users
                .Where(u => (string)u["MGMT_SYSTEM_CODE"] == code && (string)u["USER_ROLE"] == role)
                .Select(u => new { username = u["USERNAME"] as string, name = u["FULL_NAME"] as string }).ToList();

            // creating departments (P6, 2026-11-25)
            var depts = OrgChangeService.Query(db, @"
                SELECT C.MGMT_SYSTEM_CODE, C.DEPARTMENT_ID, D.DEPARTMENT_CODE, D.DEPARTMENT_NAME
                FROM dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT C JOIN dbo.TB_M_DEPARTMENT D ON D.DEPARTMENT_ID = C.DEPARTMENT_ID
                ORDER BY D.DEPARTMENT_CODE");
            object Depts(string code) => depts.Where(d => (string)d["MGMT_SYSTEM_CODE"] == code)
                .Select(d => new { id = Convert.ToInt32(d["DEPARTMENT_ID"]), code = d["DEPARTMENT_CODE"] as string, name = d["DEPARTMENT_NAME"] as string }).ToList();

            var data = OrgChangeService.Query(db, @"
                SELECT S.MGMT_SYSTEM_CODE, S.MGMT_SYSTEM_NAME, S.STANDARD_REF, S.NUMBER_CODE, S.SORT_NO, S.IS_ACTIVE,
                       dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 1) AS P1, dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 2) AS P2,
                       dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 3) AS P3, dbo.fn_MgmtSystem_NumberPattern(S.MGMT_SYSTEM_CODE, 4) AS P4,
                       dbo.fn_NumberFormat_Template(S.MGMT_SYSTEM_CODE, 1) AS T1, dbo.fn_NumberFormat_Template(S.MGMT_SYSTEM_CODE, 2) AS T2,
                       dbo.fn_NumberFormat_Template(S.MGMT_SYSTEM_CODE, 3) AS T3, dbo.fn_NumberFormat_Template(S.MGMT_SYSTEM_CODE, 4) AS T4,
                       ISNULL(S.CHANGED_BY, S.CREATED_BY) AS CHANGED_BY, ISNULL(S.CHANGED_DT, S.CREATED_DT) AS CHANGED_DT,
                       (SELECT COUNT(DISTINCT D.DOCUMENT_CODE) FROM dbo.TB_R_DOCUMENT D
                        WHERE ISNULL(D.MGMT_SYSTEM, 'QMS') = S.MGMT_SYSTEM_CODE AND ISNULL(D.DELETE_FLAG, 0) = 0) AS DOCUMENTS,
                       (SELECT COUNT(*) FROM dbo.TB_M_DOCUMENT C WHERE C.MGMT_SYSTEM = S.MGMT_SYSTEM_CODE AND C.DELETE_FLAG <> 2) AS CATEGORIES,
                       " + UsedSql + @" AS IS_USED
                FROM dbo.TB_M_MGMT_SYSTEM S ORDER BY S.SORT_NO, S.MGMT_SYSTEM_CODE")
                .Select(r =>
                {
                    string code = r["MGMT_SYSTEM_CODE"] as string;
                    return new
                    {
                        Code = code,
                        Name = r["MGMT_SYSTEM_NAME"] as string,
                        Standard = r["STANDARD_REF"] as string,
                        NumberCode = r["NUMBER_CODE"] as string,
                        SortNo = Convert.ToInt32(r["SORT_NO"]),
                        Active = Convert.ToBoolean(r["IS_ACTIVE"]),
                        Documents = Convert.ToInt32(r["DOCUMENTS"]),
                        Categories = Convert.ToInt32(r["CATEGORIES"]),
                        IsUsed = Convert.ToInt32(r["IS_USED"]) == 1,
                        Patterns = new[] { r["P1"] as string, r["P2"] as string, r["P3"] as string, r["P4"] as string },
                        Templates = new[] { r["T1"] as string, r["T2"] as string, r["T3"] as string, r["T4"] as string },
                        ChangedBy = r["CHANGED_BY"] as string,
                        ChangedDt = r["CHANGED_DT"] as DateTime?,
                        Creators = People(code, "CREATOR"),
                        CreatorDepts = Depts(code),
                        Controllers = People(code, "CONTROLLER")
                    };
                }).ToList();
            return Json(new { status = true, data });
        }

        /// <summary>Active users for the creator / Document Control pickers.</summary>
        [HttpGet]
        public JsonResult Users()
        {
            JsonResult denied = DenyWithoutMenu();
            if (denied != null) return denied;
            var data = OrgChangeService.Query(db, @"SELECT USERNAME, FULL_NAME FROM dbo.TB_M_USER
                WHERE ISNULL(DELETE_FLAG, 0) = 0 ORDER BY FULL_NAME")
                .Select(r => new { username = r["USERNAME"] as string, name = r["FULL_NAME"] as string });
            return Json(new { status = true, data });
        }

        /// <summary>Departments for the creating-department picker (P6, 2026-11-25).</summary>
        [HttpGet]
        public JsonResult Departments()
        {
            JsonResult denied = DenyWithoutMenu();
            if (denied != null) return denied;
            var departments = OrgChangeService.Query(db, @"SELECT DEPARTMENT_ID, DEPARTMENT_CODE, DEPARTMENT_NAME, DIVISION
                FROM dbo.TB_M_DEPARTMENT WHERE ISNULL(DELETE_FLAG, 0) = 0 ORDER BY DIVISION, DEPARTMENT_CODE")
                .Select(r => new { id = Convert.ToInt32(r["DEPARTMENT_ID"]), code = r["DEPARTMENT_CODE"] as string,
                                   name = r["DEPARTMENT_NAME"] as string, division = r["DIVISION"] as string });
            return Json(new { status = true, departments });
        }

        public class SaveModel
        {
            public bool IsNew { get; set; }
            public string Code { get; set; }
            public string Name { get; set; }
            public string Standard { get; set; }
            public string NumberCode { get; set; }
            public int SortNo { get; set; }
            public bool Active { get; set; }
            public List<string> Creators { get; set; } = new List<string>();
            public List<string> Controllers { get; set; } = new List<string>();
            /// <summary>Creating departments (P6): their people may create; empty = no department rule.</summary>
            public List<int> CreatorDepts { get; set; } = new List<int>();
        }

        [HttpPost]
        public JsonResult Save(SaveModel m)
        {
            JsonResult denied = DenyWithoutMenu();
            if (denied != null) return denied;
            if (!HasFunction(m.IsNew ? FunctionAdd : FunctionEdit)) return Fail("You are not authorized to use this feature.");

            string code = (m.Code ?? "").Trim().ToUpperInvariant();
            string name = (m.Name ?? "").Trim();
            string number = string.IsNullOrWhiteSpace(m.NumberCode) ? null : m.NumberCode.Trim().ToUpperInvariant();
            if (!CodePattern.IsMatch(code)) return Fail("Code: 2-10 letters or digits.");
            if (name.Length == 0) return Fail("Name is required.");
            if (number != null && !CodePattern.IsMatch(number)) return Fail("Number code: 2-10 letters or digits.");
            if (number != null && Convert.ToInt32(OrgChangeService.Scalar(db,
                    "SELECT COUNT(*) FROM dbo.TB_M_MGMT_SYSTEM WHERE NUMBER_CODE = @N AND MGMT_SYSTEM_CODE <> @C", ("@N", number), ("@C", code))) > 0)
                return Fail("Number code " + number + " is used by another system.");

            // The number patterns are set in Document Numbering (P5, 2026-11-21); a pattern built on the
            // system code needs one, so the code cannot be emptied under it.
            if (number == null && !m.IsNew && MgmtSystemService.UsesNumberCode(db, code))
                return Fail("Number code is required: the number pattern of " + code + " uses it (Document Numbering).");

            string user = GetLoginUsername();
            var creators = (m.Creators ?? new List<string>()).Where(u => !string.IsNullOrWhiteSpace(u)).Distinct().ToList();
            var controllers = (m.Controllers ?? new List<string>()).Where(u => !string.IsNullOrWhiteSpace(u)).Distinct().ToList();

            using var tx = db.Database.BeginTransaction();
            try
            {
                var existing = OrgChangeService.Query(db,
                    "SELECT NUMBER_CODE, IS_ACTIVE FROM dbo.TB_M_MGMT_SYSTEM WITH (UPDLOCK) WHERE MGMT_SYSTEM_CODE = @C", ("@C", code)).FirstOrDefault();
                if (m.IsNew)
                {
                    if (existing != null) return Fail("Code " + code + " already exists.");
                    // a new system starts inactive: set up its categories, workflows and people, then Activate
                    OrgChangeService.Execute(db, @"INSERT INTO dbo.TB_M_MGMT_SYSTEM
                        (MGMT_SYSTEM_CODE, MGMT_SYSTEM_NAME, STANDARD_REF, NUMBER_CODE, SORT_NO, IS_ACTIVE, CREATED_BY, CREATED_DT)
                        VALUES (@C, @N, @S, @NUM, @SORT, 0, @U, GETDATE())",
                        ("@C", code), ("@N", name), ("@S", Blank(m.Standard)), ("@NUM", (object)number ?? DBNull.Value),
                        ("@SORT", m.SortNo), ("@U", user));
                }
                else
                {
                    if (existing == null) return Fail("Management system " + code + " not found.");
                    int documents = Convert.ToInt32(OrgChangeService.Scalar(db,
                        "SELECT COUNT(*) FROM dbo.TB_R_DOCUMENT WHERE ISNULL(MGMT_SYSTEM, 'QMS') = @C AND ISNULL(DELETE_FLAG, 0) = 0", ("@C", code)));
                    // the number code is part of every number already given: it stays once documents exist
                    if (documents > 0 && !string.Equals(existing["NUMBER_CODE"] as string, number, StringComparison.OrdinalIgnoreCase))
                        return Fail("The number code cannot change: " + documents + " document(s) already carry it.");
                    // the active flag is changed with Activate / Deactivate (SetActive), not here
                    OrgChangeService.Execute(db, @"UPDATE dbo.TB_M_MGMT_SYSTEM SET MGMT_SYSTEM_NAME = @N, STANDARD_REF = @S, NUMBER_CODE = @NUM,
                        SORT_NO = @SORT, CHANGED_BY = @U, CHANGED_DT = GETDATE()
                        WHERE MGMT_SYSTEM_CODE = @C",
                        ("@C", code), ("@N", name), ("@S", Blank(m.Standard)), ("@NUM", (object)number ?? DBNull.Value),
                        ("@SORT", m.SortNo), ("@U", user));
                }

                // while Document Control per system is off, its list is neither shown nor changed
                var roles = DocumentControlPerSystem ? new[] { ("CREATOR", creators), ("CONTROLLER", controllers) } : new[] { ("CREATOR", creators) };
                OrgChangeService.Execute(db, "DELETE FROM dbo.TB_M_MGMT_SYSTEM_USER WHERE MGMT_SYSTEM_CODE = @C AND (USER_ROLE = 'CREATOR' OR @ALL = 1)",
                    ("@C", code), ("@ALL", DocumentControlPerSystem ? 1 : 0));
                foreach (var (role, list) in roles)
                    foreach (string u in list)
                        OrgChangeService.Execute(db, @"INSERT INTO dbo.TB_M_MGMT_SYSTEM_USER (MGMT_SYSTEM_CODE, USERNAME, USER_ROLE, CREATED_BY, CREATED_DT)
                            SELECT @C, USERNAME, @R, @U, GETDATE() FROM dbo.TB_M_USER WHERE USERNAME = @X AND ISNULL(DELETE_FLAG, 0) = 0",
                            ("@C", code), ("@R", role), ("@U", user), ("@X", u));

                OrgChangeService.Execute(db, "DELETE FROM dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT WHERE MGMT_SYSTEM_CODE = @C", ("@C", code));
                foreach (int d in (m.CreatorDepts ?? new List<int>()).Distinct())
                    OrgChangeService.Execute(db, @"INSERT INTO dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT (MGMT_SYSTEM_CODE, DEPARTMENT_ID, CREATED_BY, CREATED_DT)
                        SELECT @C, DEPARTMENT_ID, @U, GETDATE() FROM dbo.TB_M_DEPARTMENT WHERE DEPARTMENT_ID = @D",
                        ("@C", code), ("@U", user), ("@D", d));

                tx.Commit();
                return Json(new { status = true, message = "Management system " + code + " saved."
                    + (m.IsNew ? " It is inactive: set up its categories, workflows and people, then Activate it." : "") });
            }
            catch (Exception ex)
            {
                tx.Rollback();
                return Fail(ex.Message);
            }
        }

        // used = it carries documents (current or history) or has Document Categories: it can only be deactivated
        private const string UsedSql = @"CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_R_DOCUMENT X WHERE ISNULL(X.MGMT_SYSTEM, 'QMS') = S.MGMT_SYSTEM_CODE)
                         OR EXISTS (SELECT 1 FROM dbo.TB_R_DOCUMENT_HISTORY X WHERE ISNULL(X.MGMT_SYSTEM, 'QMS') = S.MGMT_SYSTEM_CODE)
                         OR EXISTS (SELECT 1 FROM dbo.TB_M_DOCUMENT X WHERE X.MGMT_SYSTEM = S.MGMT_SYSTEM_CODE AND X.DELETE_FLAG <> 2)
                         OR S.MGMT_SYSTEM_CODE = 'QMS' THEN 1 ELSE 0 END";

        /// <summary>Activate or deactivate (archive) a system: an inactive one takes no new documents.</summary>
        [HttpPost]
        public JsonResult SetActive(string code, bool active)
        {
            JsonResult denied = DenyWithoutMenu();
            if (denied != null) return denied;
            if (!HasFunction(FunctionDelete)) return Fail("You are not authorized to use this feature.");
            code = (code ?? "").Trim().ToUpperInvariant();
            if (!active && Convert.ToInt32(OrgChangeService.Scalar(db,
                    "SELECT COUNT(*) FROM dbo.TB_M_MGMT_SYSTEM WHERE IS_ACTIVE = 1 AND MGMT_SYSTEM_CODE <> @C", ("@C", code))) == 0)
                return Fail("At least one system must stay active.");
            int n = OrgChangeService.Execute(db, @"UPDATE dbo.TB_M_MGMT_SYSTEM SET IS_ACTIVE = @A, CHANGED_BY = @U, CHANGED_DT = GETDATE()
                WHERE MGMT_SYSTEM_CODE = @C", ("@A", active), ("@U", GetLoginUsername()), ("@C", code));
            return n == 0 ? Fail("Management system " + code + " not found.")
                : Json(new { status = true, message = code + (active ? " is active: it takes new documents." : " is inactive: it takes no new documents; its documents stay.") });
        }

        /// <summary>Delete a system that was never used (no document, no category); QMS stays.</summary>
        [HttpPost]
        public JsonResult Delete(string code)
        {
            JsonResult denied = DenyWithoutMenu();
            if (denied != null) return denied;
            if (!HasFunction(FunctionDelete)) return Fail("You are not authorized to use this feature.");
            code = (code ?? "").Trim().ToUpperInvariant();
            using var tx = db.Database.BeginTransaction();
            try
            {
                bool used = Convert.ToInt32(OrgChangeService.Scalar(db,
                    "SELECT " + UsedSql + " FROM dbo.TB_M_MGMT_SYSTEM S WHERE S.MGMT_SYSTEM_CODE = @C", ("@C", code)) ?? 1) == 1;
                if (used) { tx.Rollback(); return Fail(code + " has documents or categories: deactivate it instead."); }
                OrgChangeService.Execute(db, @"DELETE FROM dbo.TB_M_MGMT_SYSTEM_USER WHERE MGMT_SYSTEM_CODE = @C;
                    DELETE FROM dbo.TB_M_MGMT_SYSTEM_CREATOR_DEPT WHERE MGMT_SYSTEM_CODE = @C;
                    DELETE FROM dbo.TB_M_MGMT_SYSTEM_PATTERN_LOG WHERE MGMT_SYSTEM_CODE = @C;
                    DELETE FROM dbo.TB_M_MGMT_SYSTEM WHERE MGMT_SYSTEM_CODE = @C;", ("@C", code));
                tx.Commit();
                return Json(new { status = true, message = "Management system " + code + " deleted." });
            }
            catch (Exception ex)
            {
                tx.Rollback();
                return Fail(ex.Message);
            }
        }

        private static object Blank(string s) => string.IsNullOrWhiteSpace(s) ? DBNull.Value : s.Trim();
    }
}
