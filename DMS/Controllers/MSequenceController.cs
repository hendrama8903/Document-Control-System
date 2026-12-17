using DMS.Common.Controllers;
using DMS.Models;
using Microsoft.AspNetCore.Mvc;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace DMS.Controllers
{
    /// <summary>
    /// Master Data > Document Numbering. Redesigned 2026-11-25 (P8) into three tabs:
    ///  * Number Format - the number format of each document level (changed with a reason and an
    ///    effective date, P5/P7; Services/NumberLevelService);
    ///  * Counters - the last number used per prefix (TB_M_SEQUENCE, made by sp_GetNextSeqNo), with the
    ///    level / category of the prefix; Edit raises, Reset lowers, each with a reason
    ///    (Services/NumberCounterService, TB_M_SEQUENCE_LOG);
    /// </summary>
    public class MSequenceController : BaseController
    {
        private const string MenuUrl = "/MSequence/Index";
        public const string FunctionEdit = "MSEQUENCE-EDIT";
        public const string FunctionReset = "MSEQUENCE-RESET";
        public const string FunctionDelete = "MSEQUENCE-DELETE";

        private readonly DBContext db;
        public MSequenceController(DBContext db)
        {
            this.db = db;
        }

        private bool HasFunction(string id) => (HttpContext.Session.GetString("functionList") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(id);

        public IActionResult Index()
        {
            if (GetLoginUsername() == null) return Redirect("/Auth/Login");
            if (!HasMenuAccess(MenuUrl))
            {
                Response.StatusCode = 403;
                return View("Error403");
            }
            ViewData["Edit"] = HasFunction(FunctionEdit);
            ViewData["Reset"] = HasFunction(FunctionReset);
            ViewData["Delete"] = HasFunction(FunctionDelete);
            ViewData["Pattern"] = HasPatternFunction();
            ViewData["Title"] = "Document Numbering";
            return View();
        }

        // ---- Number format per level (P5, 2026-11-21) ----
        // A controlled numbering setting. Function MSEQUENCE-PATTERN
        // (DMS-ADMIN; grant it to another role in Role settings) may change it; everyone with the menu sees it.
        public const string FunctionPattern = "MSEQUENCE-PATTERN";

        private bool HasPatternFunction() => (HttpContext.Session.GetString("functionList") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(FunctionPattern);

        private JsonResult DenyWithoutNumberingMenu() =>
            GetLoginUsername() == null ? Json(new { status = false, message = "Session expired. Please log in again." })
            : !HasMenuAccess("/MSequence/Index") ? Json(new { status = false, message = "You are not authorized to use this feature." })
            : null;

        [HttpGet]
        public JsonResult LevelFormats()
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            return Json(new { status = true, data = Services.NumberLevelService.Get(db), company = Services.NumberLevelService.CompanyCode(db) });
        }

        [HttpGet]
        public JsonResult LevelFormatLog()
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            return Json(new { status = true, data = Services.NumberLevelService.Log(db) });
        }

        [HttpPost]
        public JsonResult SaveLevelFormats(List<string> formats, string reason, DateTime? effectiveDate)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasPatternFunction()) return Json(new { status = false, message = "You are not authorized to change number formats." });
            string error = Services.NumberLevelService.Save(db, formats, reason, GetLoginUsername(), effectiveDate);
            bool later = effectiveDate != null && effectiveDate.Value.Date > DateTime.Today;
            return error != null ? Json(new { status = false, message = error })
                : Json(new { status = true, message = later
                    ? "Number format scheduled: new documents follow it from " + effectiveDate.Value.ToString("dd MMM yyyy") + "; until then the current format stays."
                    : "Number format saved. New documents follow it; numbers already given stay." });
        }

        /// <summary>Gives levels a template directly (2026-12-14); the format library is handled behind the scenes.</summary>
        [HttpPost]
        public JsonResult SaveLevelTemplate(List<int> levels, string template, string reason, DateTime? effectiveDate)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasPatternFunction()) return Json(new { status = false, message = "You are not authorized to change number formats." });
            string error = Services.NumberLevelService.SaveTemplate(db, levels, template, reason, GetLoginUsername(), effectiveDate);
            bool later = effectiveDate != null && effectiveDate.Value.Date > DateTime.Today;
            return error != null ? Json(new { status = false, message = error })
                : Json(new { status = true, message = later
                    ? "Number format scheduled: new documents follow it from " + effectiveDate.Value.ToString("dd MMM yyyy") + "; until then the current format stays."
                    : "Number format saved. New documents follow it; numbers already given stay." });
        }

        /// <summary>Withdraws a format change still waiting for its effective date (P7, 2026-11-25).</summary>
        [HttpPost]
        public JsonResult CancelLevelFormats(int logId)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasPatternFunction()) return Json(new { status = false, message = "You are not authorized to change number formats." });
            string error = Services.NumberLevelService.CancelScheduled(db, logId, GetLoginUsername());
            return error == null ? Json(new { status = true, message = "The scheduled change was cancelled; the current format stays." })
                : Json(new { status = false, message = error });
        }

        /// <summary>Releases the format of a level that has no documents (2026-12-17), with a reason.</summary>
        [HttpPost]
        public JsonResult UnassignLevelFormat(int level, string reason)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasPatternFunction()) return Json(new { status = false, message = "You are not authorized to change number formats." });
            string error = Services.NumberLevelService.Unassign(db, level, reason, GetLoginUsername());
            return error != null ? Json(new { status = false, message = error })
                : Json(new { status = true, message = "Level " + level + " has no format now. Assign one with Change Format before its next document." });
        }

        /// <summary>P12 (2026-12-17): gives a category its own format, or (format empty) back to its level's.</summary>
        [HttpPost]
        public JsonResult SaveCategoryFormat(string category, string format, string reason)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasPatternFunction()) return Json(new { status = false, message = "You are not authorized to change number formats." });
            string error = Services.NumberCategoryService.Save(db, category, format, reason, GetLoginUsername());
            return error != null ? Json(new { status = false, message = error })
                : Json(new { status = true, message = string.IsNullOrWhiteSpace(format)
                    ? category + " follows the format of its level again. Numbers already given stay."
                    : category + " has its own format now. New documents follow it; numbers already given stay." });
        }

        [HttpGet]
        public JsonResult CategoryFormatLog(string category)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            return Json(new { status = true, data = Services.NumberCategoryService.Log(db, category) });
        }

        // ---- Number formats (P9, 2026-11-26): the template library; changed with MSEQUENCE-PATTERN ----

        [HttpGet]
        public JsonResult Formats()
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            return Json(new
            {
                status = true,
                data = Services.NumberFormatService.List(db),
                tokens = Services.NumberFormatService.Tokens.Select(t => new { token = t.Token, meaning = t.Meaning, sample = t.Sample })
            });
        }

        /// <summary>Checks a template while it is typed: the error, or null, and the number it makes.</summary>
        [HttpPost]
        public JsonResult ValidateFormat(string template, List<int> levels)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            return Json(new { status = true, error = Services.NumberFormatService.Validate(db, template, (levels ?? new List<int>()).ToArray()) });
        }

        [HttpPost]
        public JsonResult SaveFormat(Services.NumberFormatService.SaveModel m)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasPatternFunction()) return Json(new { status = false, message = "You are not authorized to change number formats." });
            string error = Services.NumberFormatService.Save(db, m, GetLoginUsername());
            return error != null ? Json(new { status = false, message = error })
                : Json(new { status = true, message = "Number format " + (m.Code ?? "").Trim().ToUpperInvariant() + " saved." + (m.IsNew ? " Choose it for a level in Number Format." : "") });
        }

        [HttpPost]
        public JsonResult FormatSetActive(string code, bool active)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasPatternFunction()) return Json(new { status = false, message = "You are not authorized to change number formats." });
            string error = Services.NumberFormatService.SetActive(db, code, active, GetLoginUsername());
            return error != null ? Json(new { status = false, message = error })
                : Json(new { status = true, message = code + (active ? " is active: it can be chosen again." : " is inactive: it is no longer offered.") });
        }

        [HttpPost]
        public JsonResult DeleteFormat(string code)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasPatternFunction()) return Json(new { status = false, message = "You are not authorized to change number formats." });
            string error = Services.NumberFormatService.Delete(db, code);
            return error != null ? Json(new { status = false, message = error }) : Json(new { status = true, message = "Number format " + code + " deleted." });
        }

        // ---- Counters (P8, 2026-11-25) ----

        [HttpGet]
        public JsonResult Counters()
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            return Json(new { status = true, data = Services.NumberCounterService.Rows(db) });
        }

        /// <summary>Deletes a counter no document carries (MSEQUENCE-DELETE), with a reason.</summary>
        [HttpPost]
        public JsonResult CounterDelete(string type, string code, string reason)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasFunction(FunctionDelete))
                return Json(new { status = false, message = "You are not authorized to delete counters." });
            try
            {
                string error = Services.NumberCounterService.Delete(db, type, code, reason, GetLoginUsername());
                return error != null ? Json(new { status = false, message = error })
                    : Json(new { status = true, message = "Counter " + code + " deleted. The next document of this prefix starts at 1." });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpGet]
        public JsonResult CounterLog(string type, string code)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            return Json(new { status = true, data = Services.NumberCounterService.Log(db, type, code) });
        }

        /// <summary>Edit (raise, MSEQUENCE-EDIT) or Reset (lower, MSEQUENCE-RESET) a counter, with a reason.</summary>
        [HttpPost]
        public JsonResult CounterChange(string type, string code, int lastNo, string reason, bool reset)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasFunction(reset ? FunctionReset : FunctionEdit))
                return Json(new { status = false, message = "You are not authorized to " + (reset ? "reset" : "edit") + " counters." });
            try
            {
                string error = Services.NumberCounterService.Change(db, type, code, lastNo, reason, reset, GetLoginUsername());
                return error != null ? Json(new { status = false, message = error })
                    : Json(new { status = true, message = "Counter " + code + " set to " + lastNo + ". The next document gets " + Services.NumberCounterService.Compose(code, lastNo + 1) + "." });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpGet]
        public IActionResult DownloadExcel()
        {
            if (GetLoginUsername() == null) return Redirect("/Auth/Login");
            if (!HasMenuAccess(MenuUrl)) return StatusCode(403);
            var rows = Services.NumberCounterService.List(db);

            IWorkbook workbook = new XSSFWorkbook();
            ISheet sheet = workbook.CreateSheet("Counters");
            var bold = workbook.CreateFont(); bold.IsBold = true;
            var head = workbook.CreateCellStyle(); head.SetFont(bold);
            head.FillForegroundColor = NPOI.HSSF.Util.HSSFColor.Grey25Percent.Index; head.FillPattern = FillPattern.SolidForeground;
            head.BorderBottom = head.BorderTop = head.BorderLeft = head.BorderRight = BorderStyle.Thin;
            var cell = workbook.CreateCellStyle();
            cell.BorderBottom = cell.BorderTop = cell.BorderLeft = cell.BorderRight = BorderStyle.Thin;

            sheet.CreateRow(0).CreateCell(0).SetCellValue("Document Numbering - Counters   Printed: " + DateTime.Now.ToString("dd MMM yyyy HH:mm") + " by " + GetLoginUsername());
            string[] headers = { "No", "Prefix", "Level", "Category", "Last Number", "Next Number", "Documents", "Highest Used", "Last Used", "Changed By", "Changed Date", "Manual Changes" };
            IRow h = sheet.CreateRow(2);
            for (int c = 0; c < headers.Length; c++) { var x = h.CreateCell(c); x.SetCellValue(headers[c]); x.CellStyle = head; }
            int r = 3, no = 1;
            foreach (var m in rows)
            {
                IRow row = sheet.CreateRow(r++);
                object[] values = { no++, m.Code, m.Level?.ToString(), m.Category, m.LastNo, m.NextNumber, m.Documents, m.HighestUsed,
                                    m.LastUsed?.ToString("dd MMM yyyy"), m.ChangedBy, m.ChangedDt?.ToString("dd MMM yyyy HH:mm"), m.Changes };
                for (int c = 0; c < values.Length; c++)
                {
                    var x = row.CreateCell(c);
                    if (values[c] is int i) x.SetCellValue(i); else x.SetCellValue(values[c] as string ?? "");
                    x.CellStyle = cell;
                }
            }
            int[] widths = { 5, 28, 7, 11, 12, 32, 11, 13, 14, 18, 18, 15 };
            for (int c = 0; c < widths.Length; c++) sheet.SetColumnWidth(c, widths[c] * 256);
            sheet.CreateFreezePane(0, 3);

            using var ms = new MemoryStream();
            workbook.Write(ms);
            return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "DOCUMENT-COUNTERS-" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".xlsx");
        }
    }
}
