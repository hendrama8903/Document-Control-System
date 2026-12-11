using DMS.Common.Controllers;
using DMS.Models;
using Microsoft.AspNetCore.Mvc;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace DMS.Controllers
{
    /// <summary>
    /// Master Data > Document Numbering. Redesigned 2026-11-25 (P8) into three tabs:
    ///  * Number Format - the pattern of each level per management system (one card per system of
    ///    Management System; changed with a reason and an effective date, P5/P7);
    ///  * Counters - the last number used per prefix (TB_M_SEQUENCE, made by sp_GetNextSeqNo), with the
    ///    system / level / category of the prefix; Edit raises, Reset lowers, each with a reason
    ///    (Services/NumberCounterService, TB_M_SEQUENCE_LOG);
    ///  * Number Mapping - old -> new numbers of renumbered documents, with an Excel download.
    /// </summary>
    public class MSequenceController : BaseController
    {
        private const string MenuUrl = "/MSequence/Index";
        public const string FunctionEdit = "MSEQUENCE-EDIT";
        public const string FunctionReset = "MSEQUENCE-RESET";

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
            ViewData["Pattern"] = HasPatternFunction();
            ViewData["Title"] = "Document Numbering";
            return View();
        }

        // ---- Number pattern per management system (P5, 2026-11-21) ----
        // Moved here from Management System: a controlled numbering setting. Function MSEQUENCE-PATTERN
        // (DMS-ADMIN; grant it to another role in Role settings) may change it; everyone with the menu sees it.
        public const string FunctionPattern = "MSEQUENCE-PATTERN";

        private bool HasPatternFunction() => (HttpContext.Session.GetString("functionList") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(FunctionPattern);

        private JsonResult DenyWithoutNumberingMenu() =>
            GetLoginUsername() == null ? Json(new { status = false, message = "Session expired. Please log in again." })
            : !HasMenuAccess("/MSequence/Index") ? Json(new { status = false, message = "You are not authorized to use this feature." })
            : null;

        [HttpGet]
        public JsonResult Patterns()
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            return Json(new { status = true, data = Services.MgmtSystemService.PatternRows(db), company = Services.MgmtSystemService.CompanyCode(db) });
        }

        [HttpGet]
        public JsonResult PatternLog(string code)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            return Json(new { status = true, data = Services.MgmtSystemService.PatternLog(db, code) });
        }

        [HttpPost]
        public JsonResult SavePattern(string code, List<string> patterns, string reason, DateTime? effectiveDate)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasPatternFunction()) return Json(new { status = false, message = "You are not authorized to change number patterns." });
            string error = Services.MgmtSystemService.SavePatterns(db, (code ?? "").Trim(), patterns, reason, GetLoginUsername(), effectiveDate);
            bool later = effectiveDate != null && effectiveDate.Value.Date > DateTime.Today;
            return error != null ? Json(new { status = false, message = error })
                : Json(new { status = true, message = later
                    ? "Number pattern of " + code + " scheduled: new documents follow it from " + effectiveDate.Value.ToString("dd MMM yyyy") + "; until then the current pattern stays."
                    : "Number pattern of " + code + " saved. New documents follow it; numbers already given stay." });
        }

        /// <summary>Withdraws a pattern change still waiting for its effective date (P7, 2026-11-25).</summary>
        [HttpPost]
        public JsonResult CancelPattern(string code, int logId)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            if (!HasPatternFunction()) return Json(new { status = false, message = "You are not authorized to change number patterns." });
            string error = Services.MgmtSystemService.CancelScheduledPattern(db, (code ?? "").Trim(), logId, GetLoginUsername());
            return error == null ? Json(new { status = true, message = "The scheduled change of " + code + " was cancelled; the current pattern stays." })
                : Json(new { status = false, message = error });
        }

        // ---- Number mapping report (P7, 2026-11-25): old number -> new number of renumbered documents ----

        [HttpGet]
        public JsonResult NumberMapping(string system, DateTime? from, DateTime? to)
        {
            JsonResult denied = DenyWithoutNumberingMenu();
            if (denied != null) return denied;
            return Json(new { status = true, data = Services.MgmtSystemService.NumberMapping(db, system, from, to) });
        }

        [HttpGet]
        public IActionResult NumberMappingExcel(string system, DateTime? from, DateTime? to)
        {
            if (GetLoginUsername() == null) return Redirect("/Auth/Login");
            if (!HasMenuAccess("/MSequence/Index")) return StatusCode(403);
            var rows = Services.MgmtSystemService.NumberMapping(db, system, from, to);

            IWorkbook workbook = new XSSFWorkbook();
            ISheet sheet = workbook.CreateSheet("Number Mapping");
            var bold = workbook.CreateFont(); bold.IsBold = true;
            var titleFont = workbook.CreateFont(); titleFont.IsBold = true; titleFont.FontHeightInPoints = 13;
            var titleStyle = workbook.CreateCellStyle(); titleStyle.SetFont(titleFont);
            var head = workbook.CreateCellStyle(); head.SetFont(bold);
            head.FillForegroundColor = NPOI.HSSF.Util.HSSFColor.Grey25Percent.Index; head.FillPattern = FillPattern.SolidForeground;
            foreach (var s in new[] { head }) { s.BorderBottom = s.BorderTop = s.BorderLeft = s.BorderRight = BorderStyle.Thin; s.WrapText = true; s.VerticalAlignment = VerticalAlignment.Center; }
            var cell = workbook.CreateCellStyle();
            cell.BorderBottom = cell.BorderTop = cell.BorderLeft = cell.BorderRight = BorderStyle.Thin; cell.VerticalAlignment = VerticalAlignment.Top; cell.WrapText = true;

            sheet.CreateRow(0).CreateCell(0).SetCellValue("Document Number Mapping (Old -> New)");
            sheet.GetRow(0).GetCell(0).CellStyle = titleStyle;
            string filter = "System: " + (string.IsNullOrWhiteSpace(system) ? "All" : system.Trim())
                + "   Period: " + (from?.ToString("dd MMM yyyy") ?? "start") + " - " + (to?.ToString("dd MMM yyyy") ?? "today")
                + "   Printed: " + DateTime.Now.ToString("dd MMM yyyy HH:mm") + " by " + GetLoginUsername();
            sheet.CreateRow(1).CreateCell(0).SetCellValue(filter);

            string[] headers = { "No", "Old Number", "New Number", "Current Number", "Document Name", "System", "Category", "Level",
                                 "Department", "Revision (New No.)", "Changed On", "Changed By", "Status of the Revision" };
            IRow headerRow = sheet.CreateRow(3);
            for (int c = 0; c < headers.Length; c++) { var h = headerRow.CreateCell(c); h.SetCellValue(headers[c]); h.CellStyle = head; }

            int r = 4, no = 1;
            foreach (var m in rows)
            {
                IRow row = sheet.CreateRow(r++);
                object[] values = { no++, m.OldCode, m.NewCode, m.CurrentCode == m.NewCode ? "" : m.CurrentCode, m.Title, m.System, m.Category,
                                    m.Level?.ToString(), m.Department, m.Revision?.ToString("00"), m.ChangedDt?.ToString("dd MMM yyyy"), m.ChangedBy, m.Status };
                for (int c = 0; c < values.Length; c++)
                {
                    var x = row.CreateCell(c);
                    if (values[c] is int i) x.SetCellValue(i); else x.SetCellValue(values[c] as string ?? "");
                    x.CellStyle = cell;
                }
            }
            if (rows.Count == 0) sheet.CreateRow(4).CreateCell(0).SetCellValue("No document was renumbered in this period.");
            r = Math.Max(r, 5) + 1;
            sheet.CreateRow(r).CreateCell(0).SetCellValue("Until the revision with the new number is approved, the old number stays in force. Current Number: the number in use today when the document was renumbered again later.");

            int[] widths = { 5, 26, 26, 26, 44, 9, 11, 7, 28, 11, 14, 24, 22 };
            for (int c = 0; c < widths.Length; c++) sheet.SetColumnWidth(c, widths[c] * 256);
            sheet.CreateFreezePane(0, 4);

            using var ms = new MemoryStream();
            workbook.Write(ms);
            return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "NUMBER-MAPPING-" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".xlsx");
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
                : Json(new { status = true, message = "Number format " + (m.Code ?? "").Trim().ToUpperInvariant() + " saved." + (m.IsNew ? " Choose it for a system in Number Format." : "") });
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
            return Json(new { status = true, data = Services.NumberCounterService.List(db) });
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
            string[] headers = { "No", "Prefix", "System", "Level", "Category", "Last Number", "Next Number", "Documents", "Highest Used", "Last Used", "Changed By", "Changed Date", "Manual Changes" };
            IRow h = sheet.CreateRow(2);
            for (int c = 0; c < headers.Length; c++) { var x = h.CreateCell(c); x.SetCellValue(headers[c]); x.CellStyle = head; }
            int r = 3, no = 1;
            foreach (var m in rows)
            {
                IRow row = sheet.CreateRow(r++);
                object[] values = { no++, m.Code, m.System, m.Level?.ToString(), m.Category, m.LastNo, m.NextNumber, m.Documents, m.HighestUsed,
                                    m.LastUsed?.ToString("dd MMM yyyy"), m.ChangedBy, m.ChangedDt?.ToString("dd MMM yyyy HH:mm"), m.Changes };
                for (int c = 0; c < values.Length; c++)
                {
                    var x = row.CreateCell(c);
                    if (values[c] is int i) x.SetCellValue(i); else x.SetCellValue(values[c] as string ?? "");
                    x.CellStyle = cell;
                }
            }
            int[] widths = { 5, 28, 9, 7, 11, 12, 32, 11, 13, 14, 18, 18, 15 };
            for (int c = 0; c < widths.Length; c++) sheet.SetColumnWidth(c, widths[c] * 256);
            sheet.CreateFreezePane(0, 3);

            using var ms = new MemoryStream();
            workbook.Write(ms);
            return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "DOCUMENT-COUNTERS-" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".xlsx");
        }
    }
}
