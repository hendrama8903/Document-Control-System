using DMS.Common.Controllers;
using DMS.Models;
using DMS.Services;
using Microsoft.AspNetCore.Mvc;

namespace DMS.Controllers
{
    /// <summary>
    /// Master Data > Appointment (Management System P4, 2026-11-20): who holds an appointed approver
    /// role - Ketua P2K3, Sekretaris P2K3 ... - by decree and period. A workflow step with such a
    /// position (Position Master scope Appointment) goes to the holder valid on the day the document
    /// enters approval. Logic: Services/AppointmentService.
    /// </summary>
    public class AppointmentController : BaseController
    {
        private const string MenuUrl = "/Appointment/Index";
        public const string FunctionAdd = "APPOINTMENT-ADD";
        public const string FunctionEdit = "APPOINTMENT-EDIT";
        public const string FunctionDelete = "APPOINTMENT-DELETE";

        private readonly DBContext db;

        public AppointmentController(DBContext db)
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
            ViewData["Title"] = "Appointment";
            return View();
        }

        private bool HasFunction(string id) => (HttpContext.Session.GetString("functionList") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(id);

        private JsonResult DenyWithoutMenu() =>
            GetLoginUsername() == null ? Json(new { status = false, message = "Session expired. Please log in again." })
            : !HasMenuAccess(MenuUrl) ? Json(new { status = false, message = "You are not authorized to use this feature." })
            : null;

        [HttpPost]
        public JsonResult Search()
        {
            JsonResult denied = DenyWithoutMenu();
            if (denied != null) return denied;
            return Json(new { status = true, data = AppointmentService.All(db) });
        }

        /// <summary>Appointed positions and active users for the form.</summary>
        [HttpGet]
        public JsonResult Options()
        {
            JsonResult denied = DenyWithoutMenu();
            if (denied != null) return denied;
            var positions = AppointmentService.Positions(db).Select(p => new { id = p.Id, name = p.Name });
            var users = OrgChangeService.Query(db, "SELECT USERNAME, FULL_NAME FROM dbo.TB_M_USER WHERE ISNULL(DELETE_FLAG, 0) = 0 ORDER BY FULL_NAME")
                .Select(r => new { username = r["USERNAME"] as string, name = r["FULL_NAME"] as string });
            return Json(new { status = true, positions, users });
        }

        public class SaveModel
        {
            public int Id { get; set; }
            public int PositionId { get; set; }
            public string Username { get; set; }
            public string DecreeNo { get; set; }
            public DateTime? ValidFrom { get; set; }
            public DateTime? ValidTo { get; set; }
            public string Remark { get; set; }
        }

        [HttpPost]
        public JsonResult Save(SaveModel m)
        {
            JsonResult denied = DenyWithoutMenu();
            if (denied != null) return denied;
            if (!HasFunction(m.Id == 0 ? FunctionAdd : FunctionEdit))
                return Json(new { status = false, message = "You are not authorized to use this feature." });
            if (m.ValidFrom == null) return Json(new { status = false, message = "Valid From is required." });

            string error = AppointmentService.Save(db, m.Id, m.PositionId, m.Username, m.DecreeNo, m.ValidFrom.Value, m.ValidTo, m.Remark, GetLoginUsername());
            return error == null
                ? Json(new { status = true, message = "Appointment saved." })
                : Json(new { status = false, message = error });
        }

        [HttpPost]
        public JsonResult Delete(int id)
        {
            JsonResult denied = DenyWithoutMenu();
            if (denied != null) return denied;
            if (!HasFunction(FunctionDelete))
                return Json(new { status = false, message = "You are not authorized to use this feature." });
            return AppointmentService.Delete(db, id, GetLoginUsername())
                ? Json(new { status = true, message = "Appointment removed. Approvals already made keep their approver." })
                : Json(new { status = false, message = "Appointment not found - refresh the page." });
        }
    }
}
