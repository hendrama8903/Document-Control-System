using DMS.Common.Controllers;
using DMS.Common.Models;
using DMS.Hubs;
using DMS.Models;
using DMS.Models.DB;
using DMS.Models.DB.Commons;
using DMS.Models.Repo;
using Hangfire;
using MDC.Models;
using MDC.Models.Repo;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using PdfSharp.Drawing;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using System.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf.Advanced;
using NPOI.POIFS.Crypt.Dsig;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Org.BouncyCastle.Asn1.Pkcs;
using Microsoft.AspNetCore.Mvc.RazorPages;
using PdfSharp.Charting;

namespace DMS.Controllers
{
    public class DocumentMaintenanceController : BaseController
    {
        DBContext db;
        private IWebHostEnvironment Environment;
        private readonly PrintingService printingService;
        private readonly IBackgroundJobClient backgroundJobClient;
        private EmailService EmailService;
        private IHubContext<NotificationsHub> _hubContext;

        public DocumentMaintenanceController(DBContext db, IOptions<EmailConfiguration> options, IWebHostEnvironment environment,
            PrintingService printingService, IBackgroundJobClient backgroundJobClient, IHubContext<NotificationsHub> hubContext)
        {
            this.db = db;
            Environment = environment;
            EmailService = new EmailService(options, environment);
            this.printingService = printingService;
            this.backgroundJobClient = backgroundJobClient;
            _hubContext = hubContext;
        }

        private DocumentMaintenanceRepo documentMaintenanceRepo = DocumentMaintenanceRepo.Instance;
        private P4DMaintenanceRepo p4DMaintenanceRepo = P4DMaintenanceRepo.Instance;
        private DepartmentMasterRepo departmentMasterRepo = DepartmentMasterRepo.Instance;
        private DivisionMasterRepo divisionMasterRepo = DivisionMasterRepo.Instance;
        private SectionMasterRepo sectionMasterRepo = SectionMasterRepo.Instance;
        private DocumentMasterRepo documentMasterRepo = DocumentMasterRepo.Instance;
        private MSystemRepo mSystemRepo = MSystemRepo.Instance;
        private ApprovalRepo approvalRepo = ApprovalRepo.Instance;
        private LogMonitoringRepo logRepo = LogMonitoringRepo.Instance;
        private DocumentLogRepo documentLogRepo = DocumentLogRepo.Instance;
        private P4DMaintenanceRepo P4DMaintenanceRepo = P4DMaintenanceRepo.Instance;

        public IActionResult Index(string DOCUMENT_CODE)
        {
            if (HttpContext.Session.GetString("USERNAME") == null)
            {
                string param = "/DocumentMaintenance/Index?DOCUMENT_CODE=" + DOCUMENT_CODE;
                return RedirectToAction("Login", "Auth", new { param });
            }
            else
            {
                string menuURLList = HttpContext.Session.GetString("menuURL");

                if (!menuURLList.Contains("/DocumentMaintenance/Index"))
                {
                    Response.StatusCode = 403;
                    return View("Error403");
                }
            }

            SetPageViewData();
            ViewData["Title"] = "Document Preparation";
            return View();
        }

        /// <summary>
        /// New Document on its own page (2026-11-19, was a popup on Index): the same form
        /// (_PopupForm, rendered without the modal) and the same script. ?revise=CODE opens it as a
        /// revision of that document. Saving goes to AddEdit as before.
        /// </summary>
        public IActionResult Create(string revise)
        {
            if (HttpContext.Session.GetString("USERNAME") == null)
            {
                string param = "/DocumentMaintenance/Create" + (string.IsNullOrEmpty(revise) ? "" : "?revise=" + Uri.EscapeDataString(revise));
                return RedirectToAction("Login", "Auth", new { param });
            }
            string menuURLList = HttpContext.Session.GetString("menuURL") ?? "";
            if (!menuURLList.Contains("/DocumentMaintenance/Index")
                || !(HttpContext.Session.GetString("functionList") ?? "").Contains("DOCUMENT-ADD"))
            {
                Response.StatusCode = 403;
                return View("Error403");
            }

            SetPageViewData();
            ViewData["PageMode"] = true;
            ViewData["Revise"] = revise;
            ViewData["Title"] = string.IsNullOrEmpty(revise) ? "New Document" : "Revise Document";
            return View("Create");
        }

        // Rights and lists used by the list page and by the New Document page.
        private void SetPageViewData()
        {
            string functions = HttpContext.Session.GetString("functionList") ?? "";
            ViewData["Add"] = functions.Contains("DOCUMENT-ADD");
            ViewData["Edit"] = functions.Contains("DOCUMENT-EDIT");
            ViewData["Delete"] = functions.Contains("DOCUMENT-DELETE");
            ViewData["Download"] = functions.Contains("DOCUMENT-DOWNLOAD");
            ViewData["Approve"] = functions.Contains("DOCUMENT-APPROVE");
            ViewData["Delete-FilePath"] = functions.Contains("DOCUMENT-DELETE-FILEPATH");
            // More than one department = a PIC (Departments Handled) or Div Head: Division and
            // Department stay open in the form (2026-11-17).
            ViewData["DocumentDepartmentCount"] = Services.DocumentOrgService.DepartmentCount(db, GetLoginUsername());

            // Kode dokumen yang punya master template pengesahan (wwwroot/document/Template/{CODE}.xls
            // atau .xlsx) - dipakai toolbar utk menampilkan tombol "Download Template" hanya utk kode
            // yang memang punya filenya. Sama seperti DocumentMasterController.Index().
            string templateFolder = System.IO.Path.Combine(Environment.WebRootPath, "document", "Template");
            var templateCodes = System.IO.Directory.Exists(templateFolder)
                ? System.IO.Directory.GetFiles(templateFolder, "*.xls")
                    .Concat(System.IO.Directory.GetFiles(templateFolder, "*.xlsx"))
                    .Select(f => System.IO.Path.GetFileNameWithoutExtension(f))
                    .Distinct()
                    .ToList()
                : new List<string>();
            ViewData["TemplateCodes"] = System.Text.Json.JsonSerializer.Serialize(templateCodes);
        }

        // Daftar divisi utk checkbox "Related Division" (fitur SPR/SIPOCOR Level 2,
        // request Hendra 2026-08-20) - baca langsung dari TB_M_DIVISION (Division
        // Master), BUKAN dari TB_M_SYSTEM SYSTEM_TYPE='DIVISION' yang dipakai
        // dropdown Division di form ini - dua sumber itu ternyata sudah tidak
        // sinkron (TB_M_SYSTEM masih bawa kode lama ASY/BDY/BPD/LCD/PPP yang
        // sudah tidak ada di Division Master, dan sebaliknya tidak punya
        // PCE/PID/PMA yang sudah ada di Division Master).
        public JsonResult GetRelatedDivisionOptions()
        {
            try
            {
                IList<DivisionMaster> divisions = divisionMasterRepo
                    .Search(new DivisionMaster(), db, null, null)
                    .OrderBy(x => x.DIVISION_CODE)
                    .ToList();

                var list = divisions.Select(x => new { code = x.DIVISION_CODE, name = x.DIVISION_NAME }).ToList();
                return Json(new { status = true, data = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // Detail per template (nama/deskripsi kategori, format, ukuran file) utk popup "Template Center"
        // di toolbar Document Preparation - dipanggil on-demand saat tombol Template diklik, bukan
        // saat Index() supaya tidak query DocumentMaster tiap load halaman.
        public JsonResult GetTemplateList()
        {
            try
            {
                string templateFolder = System.IO.Path.Combine(Environment.WebRootPath, "document", "Template");
                var files = System.IO.Directory.Exists(templateFolder)
                    ? System.IO.Directory.GetFiles(templateFolder, "*.xls")
                        .Concat(System.IO.Directory.GetFiles(templateFolder, "*.xlsx"))
                        .GroupBy(f => System.IO.Path.GetFileNameWithoutExtension(f))
                        .Select(g => g.First())
                        .ToList()
                    : new List<string>();

                // template files are named by their key: QMS the code, other systems SYSTEM_CODE (P3)
                var fileByKey = files.ToDictionary(f => System.IO.Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase);

                // Every active category of an active management system (2026-11-27), not only the
                // ones with a file, so a missing template shows as missing instead of not at all.
                // Level 4 forms are printed as filled in and have no template, unless one was uploaded.
                var categories = Services.OrgChangeService.Query(db,
                    "SELECT D.DOCUMENT_CODE, D.DOCUMENT_NAME, D.LEVEL, ISNULL(NULLIF(D.MGMT_SYSTEM, ''), 'QMS') AS MGMT_SYSTEM, " +
                    "       ISNULL(M.SORT_NO, 99) AS SORT_NO " +
                    "FROM TB_M_DOCUMENT D " +
                    "LEFT JOIN TB_M_MGMT_SYSTEM M ON M.MGMT_SYSTEM_CODE = ISNULL(NULLIF(D.MGMT_SYSTEM, ''), 'QMS') " +
                    "WHERE ISNULL(D.DELETE_FLAG, 0) = 0 AND ISNULL(M.IS_ACTIVE, 1) = 1");

                var list = new List<object>();
                var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in categories
                    .OrderBy(r => Convert.ToInt32(r["SORT_NO"]))
                    .ThenBy(r => r["LEVEL"] == null ? 9 : Convert.ToInt32(r["LEVEL"]))
                    .ThenBy(r => r["DOCUMENT_CODE"]?.ToString()))
                {
                    string system = c["MGMT_SYSTEM"].ToString();
                    string code = c["DOCUMENT_CODE"]?.ToString() ?? "";
                    string key = Services.MgmtSystemService.TemplateKey(system, code);
                    int level = c["LEVEL"] == null ? 0 : Convert.ToInt32(c["LEVEL"]);
                    fileByKey.TryGetValue(key, out string file);
                    if (file == null && level >= 4) continue;
                    if (!listed.Add(key)) continue;

                    var info = file != null ? new System.IO.FileInfo(file) : null;
                    list.Add(new
                    {
                        key,
                        code,
                        system,
                        level,
                        name = c["DOCUMENT_NAME"]?.ToString() ?? code,
                        hasFile = info != null,
                        format = info?.Extension.TrimStart('.').ToUpper(),
                        sizeKb = info != null ? Math.Ceiling(info.Length / 1024.0) : 0
                    });
                }

                return Json(new { status = true, data = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetByKey(DocumentMaintenance data)
        {
            try
            {
                DocumentMaintenance result = documentMaintenanceRepo.Search(data, null, db, 1, 1).FirstOrDefault();
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public ActionResult Search(DocumentMaintenance data, bool initialMode)
        {
            try
            {
                var draw = Request.Form["draw"].FirstOrDefault();
                var start = Request.Form["start"].FirstOrDefault();
                var length = Request.Form["length"].FirstOrDefault();
                int pageSize = length != null ? Convert.ToInt32(length) : 0;
                int skip = start != null ? Convert.ToInt32(start) : 0;
                int pageNumber = skip / pageSize + 1;
                int recordsTotal = 0;
                if (initialMode == true)
                {
                    var jsonData = new { draw = draw, recordsFiltered = recordsTotal, recordsTotal = recordsTotal, data = "" };
                    return Ok(jsonData);
                }
                else
                {
                    // Dokumen hasil Legacy Document Import sudah jadi dokumen master
                    // (hardcopy berstempel MASTER) - disembunyikan dari grid Index ini
                    // (request Hendra 2026-08-28). Dipaksa di sini, bukan dari input
                    // client, supaya lookup lain yang reuse documentMaintenanceRepo.Search()
                    // (preview, download, approval, dst.) tidak ikut kena.
                    data.EXCLUDE_MIGRATION_FLAG = "1";

                    var listData = documentMaintenanceRepo.Search(data, GetLoginUsername(), db, pageNumber, pageSize);
                    var dataCount = documentMaintenanceRepo.Search(data, GetLoginUsername(), db, null, null).Count;
                    recordsTotal = dataCount;
                    var jsonData = new { draw = draw, recordsFiltered = recordsTotal, recordsTotal = recordsTotal, data = listData };
                    return Ok(jsonData);
                }
            }
            catch (Exception ex)
            {
                return Json("Error : " + ex.Message);
            }
        }

        public ActionResult SearchHistory(DocumentHistory data, bool initialMode)
        {
            try
            {
                var draw = Request.Form["draw"].FirstOrDefault();
                var start = Request.Form["start"].FirstOrDefault();
                var length = Request.Form["length"].FirstOrDefault();
                int pageSize = length != null ? Convert.ToInt32(length) : 0;
                int skip = start != null ? Convert.ToInt32(start) : 0;
                int pageNumber = skip / pageSize + 1;
                int recordsTotal = 0;
                if (initialMode == true)
                {
                    var jsonData = new { draw = draw, recordsFiltered = recordsTotal, recordsTotal = recordsTotal, data = "" };
                    return Ok(jsonData);
                }
                else
                {
                    var listData = documentMaintenanceRepo.SearchHistory(data, GetLoginUsername(), db, pageNumber, pageSize);
                    var dataCount = documentMaintenanceRepo.SearchHistory(data, GetLoginUsername(), db, null, null).Count;
                    recordsTotal = dataCount;
                    var jsonData = new { draw = draw, recordsFiltered = recordsTotal, recordsTotal = recordsTotal, data = listData };
                    return Ok(jsonData);
                }
            }
            catch (Exception ex)
            {
                return Json("Error : " + ex.Message);
            }
        }

        public ActionResult SearchDocumentLog(DocumentLog data)
        {
            try
            {
                var draw = Request.Form["draw"].FirstOrDefault();
                var start = Request.Form["start"].FirstOrDefault();
                var length = Request.Form["length"].FirstOrDefault();
                int pageSize = length != null ? Convert.ToInt32(length) : 0;
                int skip = start != null ? Convert.ToInt32(start) : 0;
                int pageNumber = skip / pageSize + 1;
                int recordsTotal = 0;
                var listData = documentLogRepo.Search(data, db, pageNumber, pageSize);
                var dataCount = documentLogRepo.Search(data, db, null, null).Count;
                recordsTotal = dataCount;
                var jsonData = new { draw = draw, recordsFiltered = recordsTotal, recordsTotal = recordsTotal, data = listData };
                return Ok(jsonData);
            }
            catch (Exception ex)
            {
                return Json("Error : " + ex.Message);
            }
        }

        // Document Log popup (2026-12-09), shared by Document Preparation and Document Registration:
        // every log row of one document with the user's full name; the popup counts them itself.
        public JsonResult GetDocumentLog(int documentTransactionId)
        {
            if (GetLoginUsername() == null)
            {
                return Json(new { status = false, message = "Your session has ended. Please sign in again." });
            }

            try
            {
                IList<DocumentLog> rows = documentLogRepo.Search(new DocumentLog { DOCUMENT_TRANSACTION_ID = documentTransactionId }, db, null, null);
                Dictionary<string, string> names = UserRepo.Instance.Search(new User(), db, null, null)
                    .Where(u => !string.IsNullOrEmpty(u.USERNAME))
                    .GroupBy(u => u.USERNAME, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().FULL_NAME, StringComparer.OrdinalIgnoreCase);

                var data = rows.Select(r => new
                {
                    r.LOG_TYPE,
                    r.CREATED_BY,
                    FULL_NAME = r.CREATED_BY != null && names.TryGetValue(r.CREATED_BY, out string name) ? name : null,
                    r.CREATED_DT
                });
                return Json(new { status = true, data });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult CountTotalLog(DocumentLog data)
        {
            try
            {
                int totalView = documentLogRepo.Search(new DocumentLog { DOCUMENT_TRANSACTION_ID = data.DOCUMENT_TRANSACTION_ID, LOG_TYPE = "1" }, db, null, null).Count();
                int totalPrint = documentLogRepo.Search(new DocumentLog { DOCUMENT_TRANSACTION_ID = data.DOCUMENT_TRANSACTION_ID, LOG_TYPE = "2" }, db, null, null).Count();
                int totalDownload = documentLogRepo.Search(new DocumentLog { DOCUMENT_TRANSACTION_ID = data.DOCUMENT_TRANSACTION_ID, LOG_TYPE = "3" }, db, null, null).Count();
                int totalPublished = documentLogRepo.Search(new DocumentLog { DOCUMENT_TRANSACTION_ID = data.DOCUMENT_TRANSACTION_ID, LOG_TYPE = "4" }, db, null, null).Count();

                return Json(new { status = true, totalView = totalView, totalPrint = totalPrint, totalDownload = totalDownload, totalPublished = totalPublished });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDepartmentCode(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DepartmentMaster oDepartmentMaster = new DepartmentMaster();
                if (q != null)
                    oDepartmentMaster.DEPARTMENT_CODE = '*' + q + '*';

                int result, pageInt;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 1;
                }

                IList<DepartmentMaster> dataList = departmentMasterRepo.Search(oDepartmentMaster, db, pageInt, int.Parse(pageLimit))
                    .GroupBy(x => x.DEPARTMENT_CODE).Select(x => x.First()).ToList();

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.DEPARTMENT_CODE, id = data.DEPARTMENT_ID.ToString() });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentNo(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentMaintenance oDocumentMaintenance = new DocumentMaintenance();
                if (q != null)
                    oDocumentMaintenance.DOCUMENT_CODE = '*' + q + '*';

                int result, pageInt, skip;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 0;
                }

                skip = pageInt * int.Parse(pageLimit);

                IList<DocumentMaintenance> dataList = documentMaintenanceRepo.Search(oDocumentMaintenance, null, db, null, null)
                    .GroupBy(x => new { x.DOCUMENT_CODE }).Select(x => x.FirstOrDefault()).Skip(skip).Take(int.Parse(pageLimit)).ToList();

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.DOCUMENT_CODE, id = data.DOCUMENT_CODE });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentNoLoginBased(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentMaintenance oDocumentMaintenance = new DocumentMaintenance();
                oDocumentMaintenance.DEPARTMENT_ID = GetLoginDepartmentId();

                if (q != null)
                    oDocumentMaintenance.DOCUMENT_CODE = '*' + q + '*';

                int result, pageInt, skip;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 0;
                }

                skip = pageInt * int.Parse(pageLimit);

                IList<DocumentMaintenance> dataList = documentMaintenanceRepo.Search(oDocumentMaintenance, null, db, null, null)
                    .GroupBy(x => new { x.DOCUMENT_CODE }).Select(x => x.FirstOrDefault()).Skip(skip).Take(int.Parse(pageLimit)).ToList();

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.DOCUMENT_CODE, id = data.DOCUMENT_CODE });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentName(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentMaintenance oDocumentMaintenance = new DocumentMaintenance();

                if (q != null)
                    oDocumentMaintenance.DOCUMENT_TRANSACTION_NAME = '*' + q + '*';

                int result, pageInt, skip;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 0;
                }

                skip = pageInt * int.Parse(pageLimit);

                IList<DocumentMaintenance> dataList = documentMaintenanceRepo.Search(oDocumentMaintenance, null, db, null, null)
                    .GroupBy(x => new { x.DOCUMENT_CODE }).Select(x => x.FirstOrDefault()).Skip(skip).Take(int.Parse(pageLimit)).ToList();

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.DOCUMENT_TRANSACTION_NAME, id = data.DOCUMENT_TRANSACTION_NAME });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentNameLoginBased(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentMaintenance oDocumentMaintenance = new DocumentMaintenance();
                oDocumentMaintenance.DEPARTMENT_ID = GetLoginDepartmentId();

                if (q != null)
                    oDocumentMaintenance.DOCUMENT_TRANSACTION_NAME = '*' + q + '*';

                int result, pageInt, skip;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 0;
                }

                skip = pageInt * int.Parse(pageLimit);

                IList<DocumentMaintenance> dataList = documentMaintenanceRepo.Search(oDocumentMaintenance, null, db, null, null)
                    .GroupBy(x => new { x.DOCUMENT_CODE }).Select(x => x.FirstOrDefault()).Skip(skip).Take(int.Parse(pageLimit)).ToList();

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.DOCUMENT_TRANSACTION_NAME, id = data.DOCUMENT_TRANSACTION_NAME });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentCodeLoginBased(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentMaintenance oDocumentMaintenance = new DocumentMaintenance();
                oDocumentMaintenance.DEPARTMENT_ID = GetLoginDepartmentId();
                oDocumentMaintenance.NOT_EXIST_FLAG = "1";
                oDocumentMaintenance.STATUS = "1";

                // P4D Register Document (2026-11-26): search by number OR title, and each item
                // carries the title, revision and department for a two-line result.
                // page is 1-based (Select2 sends nothing for the first page, then 2, 3, ...);
                // the old code skipped a whole page for page 2.
                int size = int.TryParse(pageLimit, out int s) && s > 0 ? Math.Min(s, 50) : 10;
                int pageNo = int.TryParse(page, out int p) && p > 0 ? p : 1;
                string term = (q ?? "").Trim();

                var matches = documentMaintenanceRepo.Search(oDocumentMaintenance, null, db, null, null)
                    .GroupBy(x => x.DOCUMENT_CODE).Select(x => x.First())
                    .Where(x => term.Length == 0
                        || (x.DOCUMENT_CODE ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)
                        || (x.DOCUMENT_TRANSACTION_NAME ?? "").Contains(term, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(x => x.DOCUMENT_CODE)
                    .ToList();

                var items = matches.Skip((pageNo - 1) * size).Take(size)
                    .Select(x => new
                    {
                        id = x.DOCUMENT_TRANSACTION_ID.ToString(),
                        text = x.DOCUMENT_CODE,
                        name = x.DOCUMENT_TRANSACTION_NAME,
                        revision = x.REVISION,
                        department = x.DEPARTMENT_CODE,
                    })
                    .ToList();
                return Json(new { status = true, items, more = pageNo * size < matches.Count });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentNoAllowedRevision(string q, string pageLimit, string page)
        {
            try
            {
                DocumentMaintenance oDocumentMaintenance = new DocumentMaintenance();
                oDocumentMaintenance.DEPARTMENT_ID = GetLoginDepartmentId();
                oDocumentMaintenance.REVISION_ALLOWAL_FLAG = "1";

                // Search by document number OR name, here rather than in the SP: the SP only
                // matches DOCUMENT_CODE and builds its LIKE by string concatenation.
                // page is 1-based (Select2 sends nothing for the first page, then 2, 3, ...).
                int size = int.TryParse(pageLimit, out int s) && s > 0 ? Math.Min(s, 50) : 20;
                int pageNo = int.TryParse(page, out int p) && p > 0 ? p : 1;
                string term = (q ?? "").Trim();

                var matches = documentMaintenanceRepo.Search(oDocumentMaintenance, GetLoginUsername(), db, null, null)
                    .GroupBy(x => x.DOCUMENT_CODE).Select(x => x.First())
                    .Where(x => term.Length == 0
                        || (x.DOCUMENT_CODE ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)
                        || (x.DOCUMENT_TRANSACTION_NAME ?? "").Contains(term, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(x => x.DOCUMENT_CODE)
                    .ToList();

                var items = matches.Skip((pageNo - 1) * size).Take(size)
                    .Select(x => new { id = x.DOCUMENT_CODE, text = x.DOCUMENT_CODE, name = x.DOCUMENT_TRANSACTION_NAME, revision = x.REVISION })
                    .ToList();

                return Json(new { status = true, items, total = matches.Count, more = pageNo * size < matches.Count });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentCode(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentMaster oDocumentMaster = new DocumentMaster();
                if (q != null)
                    oDocumentMaster.DOCUMENT_CODE = '*' + q + '*';

                int result, pageInt;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 1;
                }

                // one entry per category: a code may repeat across management systems (P3, 2026-11-20),
                // so a non-QMS category shows its system (K3L · PRO)
                IList<DocumentMaster> dataList = documentMasterRepo.Search(oDocumentMaster, db, pageInt, int.Parse(pageLimit));
                var categorySystems = Services.MgmtSystemService.CategorySystems(db);

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    string system = data.DOCUMENT_ID != null && categorySystems.TryGetValue(data.DOCUMENT_ID.Value, out var s) ? s : "QMS";
                    list.Add(new Select2() { text = Services.MgmtSystemService.CategoryLabel(system, data.DOCUMENT_CODE), id = string.Concat(data.DOCUMENT_ID.ToString(), "|", data.LEVEL.ToString()) });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // mgmtSystem (P3, 2026-11-20): only the categories of the system chosen in the form
        public JsonResult GetDocumentCodeByLevel(string q, string pageLimit, string page, string param, string mgmtSystem = null)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentMaster oDocumentMaster = new DocumentMaster();
                if (q != null)
                    oDocumentMaster.DOCUMENT_CODE = '*' + q + '*';

                if (param != null)
                    oDocumentMaster.LEVEL = int.Parse(param);

                if (!string.IsNullOrWhiteSpace(mgmtSystem))
                    oDocumentMaster.MGMT_SYSTEM = mgmtSystem.Trim();

                int result, pageInt;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 1;
                }

                // one entry per category: a code may repeat across management systems (P3, 2026-11-20),
                // so a non-QMS category shows its system (K3L · PRO)
                IList<DocumentMaster> dataList = documentMasterRepo.Search(oDocumentMaster, db, pageInt, int.Parse(pageLimit));
                var categorySystems = Services.MgmtSystemService.CategorySystems(db);

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    string system = data.DOCUMENT_ID != null && categorySystems.TryGetValue(data.DOCUMENT_ID.Value, out var s) ? s : "QMS";
                    list.Add(new Select2() { text = Services.MgmtSystemService.CategoryLabel(system, data.DOCUMENT_CODE), id = string.Concat(data.DOCUMENT_ID.ToString(), "|", data.LEVEL.ToString()) });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }
        public JsonResult GenerateDocumentNo()
        {
            try
            {
                DocumentMaintenance result = documentMaintenanceRepo.GenerateDocumentNo(db);
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetManualNoPrefix(int? levelCode, string division, int? departmentId, string sectionCode,
            int? documentId, string processCode, string companyCode, DateTime? documentDate, string mgmtSystem = null,
            string parentDocumentCode = null)
        {
            try
            {
                string prefix = documentMaintenanceRepo.GetManualNoPrefix(
                    levelCode, division, departmentId, sectionCode, documentId, processCode, companyCode, documentDate, db, mgmtSystem,
                    parentDocumentCode);

                if (string.IsNullOrEmpty(prefix))
                {
                    return Json(new { status = false, message = "Belum bisa membentuk prefix nomor - lengkapi field yang wajib diisi terlebih dahulu." });
                }

                return Json(new { status = true, prefix = prefix });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>Management systems the login user may create documents in (form, 2026-11-19).</summary>
        [HttpGet]
        public JsonResult GetMgmtSystemOptions()
        {
            if (GetLoginUsername() == null) return Json(new { status = false, message = "Session expired." });
            return Json(new { status = true, items = Services.MgmtSystemService.CreatableSystems(db, GetLoginUsername()) });
        }

        /// <summary>Parent documents a new Level 4 form of this system may be numbered from (P2, 2026-11-20).</summary>
        [HttpGet]
        public JsonResult GetParentDocuments(string mgmtSystem, string q)
        {
            if (GetLoginUsername() == null) return Json(new { status = false, message = "Session expired." });
            return Json(new { status = true, items = Services.MgmtSystemService.ParentDocuments(db, mgmtSystem, q) });
        }

        /// <summary>The management system of the document being revised (it keeps it).</summary>
        [HttpGet]
        public JsonResult GetDocumentMgmtSystem(string documentCode)
        {
            if (GetLoginUsername() == null) return Json(new { status = false, message = "Session expired." });
            return Json(new { status = true, system = Services.MgmtSystemService.OfDocument(db, documentCode) });
        }

        /// <summary>
        /// Pratinjau approval chain di form Document Preparation sebelum disimpan:
        /// alur yang berlaku (khusus kategori / default level) dan siapa approvernya,
        /// dihitung dengan fungsi yang sama dengan sp_WorkflowDoc_Create (2026-11-06).
        /// </summary>
        public JsonResult GetApprovalPreview(int? levelCode, int? documentId, string creator, string division, int? departmentId, string sectionCode)
        {
            try
            {
                if (levelCode == null || string.IsNullOrWhiteSpace(creator))
                {
                    return Json(new { status = true, ready = false });
                }
                // Approvers of the document's department (owner), see fn_WorkflowDoc_Steps (2026-11-17).
                List<WorkflowPreviewStep> steps = WorkflowDocRepo.Instance.Preview(levelCode, documentId, creator, db, division, departmentId, sectionCode);
                return Json(new { status = true, ready = true, steps });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // ---------- Organisation choices in Document Preparation (2026-11-17) ----------
        // Own position department, or the Departments Handled of a PIC
        // (dbo.fn_User_DocumentDepartments). Select2 format.

        public JsonResult GetDocumentDivisions(string q)
        {
            if (GetLoginUsername() == null) return Json(new { status = false, message = "Session expired." });
            try
            {
                return Json(new { status = true, items = Services.DocumentOrgService.Divisions(db, GetLoginUsername(), q) });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentDepartments(string q, string param)
        {
            if (GetLoginUsername() == null) return Json(new { status = false, message = "Session expired." });
            try
            {
                return Json(new { status = true, items = Services.DocumentOrgService.Departments(db, GetLoginUsername(), param, q) });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentCreators(string q, string param)
        {
            if (GetLoginUsername() == null) return Json(new { status = false, message = "Session expired." });
            try
            {
                if (!int.TryParse(param, out int departmentId)) return Json(new { status = true, items = new List<Select2>() });
                return Json(new { status = true, items = Services.DocumentOrgService.Creators(db, GetLoginUsername(), departmentId, q) });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Analisis dampak revisi (OCR tahap 2, 2026-11-06): dokumen lain yang menyebut
        /// nomor dokumen yang sedang direvisi, dari indeks teks isi dokumen.
        /// </summary>
        public JsonResult GetDocumentReferences(string documentCode)
        {
            if (HttpContext.Session.GetString("USERNAME") == null)
                return Json(new { status = false, message = "Session expired." });
            try
            {
                var references = Services.DocumentInsightService.GetReferences(db, documentCode);
                return Json(new { status = true, data = references });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Cek file sebelum disimpan (OCR tahap 2, 2026-11-06): identik dengan revisi
        /// sebelumnya, memuat nomor dokumen lain, atau tidak memuat judul. Hanya
        /// peringatan - tidak memblokir Save.
        /// </summary>
        [HttpPost]
        [RequestSizeLimit(25 * 1024 * 1024)]
        public JsonResult CheckUploadFile(string revisedDocumentCode, string title, int? documentId)
        {
            if (HttpContext.Session.GetString("USERNAME") == null)
                return Json(new { status = false, message = "Session expired." });
            try
            {
                if (!Request.HasFormContentType || Request.Form.Files.Count == 0)
                    return Json(new { status = false, message = "No file." });
                IFormFile file = Request.Form.Files[0];
                string extension = Path.GetExtension(file.FileName).ToLowerInvariant();
                if (extension != ".xls" && extension != ".xlsx")
                    return Json(new { status = true, warnings = new string[0], notes = new string[0] });

                var check = Services.DocumentInsightService.CheckUpload(db, Environment.WebRootPath, file, revisedDocumentCode, title);

                // Cells too narrow for their value print ##### on the approval sheet (2026-11-27):
                // the sheet is printed from this file, so it is checked here, not only the template.
                // One card per field (the same marker sits on every sheet), named by the label
                // written beside it in the file.
                object widthIssues = new object[0];
                object autoMark = null;
                try
                {
                    using var workbook = new DevExpress.Spreadsheet.Workbook();
                    using (Stream stream = file.OpenReadStream())
                    {
                        workbook.LoadDocument(stream, extension == ".xls"
                            ? DevExpress.Spreadsheet.DocumentFormat.Xls
                            : DevExpress.Spreadsheet.DocumentFormat.Xlsx);
                    }

                    // An old file without DCS_ markers (2026-12-10): what Save will add from the
                    // category template, or what it cannot find - the same check Save runs.
                    if (documentId != null && !Services.TemplateMarkerService.HasMarkers(workbook)
                        && Services.TemplateMarkerService.RequiresMarkers(documentId) && !IsUnsignedCategory(documentId))
                    {
                        var marked = Services.TemplateAutoMarkService.Apply(workbook,
                            Services.TemplateAutoMarkService.CategoryTemplatePath(db, Environment.WebRootPath, documentId));
                        autoMark = new
                        {
                            ok = marked.Ok,
                            attempted = marked.Attempted,
                            template = marked.TemplateName,
                            moved = marked.Placed.Any(p => p.Moved),
                            found = marked.PlacedByField().Select(x => new { field = x.Field, label = x.Label, sheets = x.Sheets }),
                            missing = marked.MissingForCard().Select(x => new { label = x.Label, sheets = x.Sheets }),
                        };
                    }

                    widthIssues = Services.TemplateMarkerService.WidthIssues(workbook)
                        .GroupBy(x => x.Field)
                        .Select(g => new
                        {
                            field = g.Key,
                            label = g.First().Label,
                            sample = g.First().Sample,
                            isNumber = g.First().IsNumber,
                            sheets = g.Select(x => x.Sheet).Distinct().ToList(),
                            detail = string.Join("; ", g.Select(x => $"{x.Sheet}!{x.Cell}: {x.WidthPx} px, needs ±{x.NeededPx} px")),
                        })
                        .ToList();
                }
                catch
                {
                    // advice only
                }

                // the category's template, for "Latest template"
                string templateKey = null;
                if (documentId != null)
                {
                    var row = Services.OrgChangeService.Query(db,
                        "SELECT DOCUMENT_CODE, ISNULL(NULLIF(MGMT_SYSTEM, ''), 'QMS') AS MGMT_SYSTEM FROM TB_M_DOCUMENT WHERE DOCUMENT_ID = @id",
                        ("@id", documentId.Value)).FirstOrDefault();
                    if (row != null)
                    {
                        string key = Services.MgmtSystemService.TemplateKey(row["MGMT_SYSTEM"].ToString(), row["DOCUMENT_CODE"]?.ToString());
                        string folder = Path.Combine(Environment.WebRootPath, "document", "Template");
                        if (System.IO.File.Exists(Path.Combine(folder, key + ".xls")) || System.IO.File.Exists(Path.Combine(folder, key + ".xlsx")))
                            templateKey = key;
                    }
                }

                return Json(new { status = true, warnings = check.Warnings, notes = check.Notes, textLength = check.TextLength, widthIssues, templateKey, autoMark });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetLevelByDocumentCode(DocumentMaster data)
        {
            try
            {
                DocumentMaster result = documentMasterRepo.GetByKey(data, db);
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDataByDocumentNo(DocumentMaintenance data)
        {
            try
            {
                DocumentMaintenance result = documentMaintenanceRepo.Search(data, null, db, 1, 1).FirstOrDefault();

                // The creator of a revision is the login user; the form shows the full name,
                // like the Creator list (User/GetUserNameByDepartmentId: id USERNAME, text FULL_NAME).
                string username = GetLoginUsername();
                User me = UserRepo.Instance.GetByKey(new User { USERNAME = username }, db);
                var creator = new { id = username, text = string.IsNullOrWhiteSpace(me?.FULL_NAME) ? username : me.FULL_NAME };

                return Json(new { status = true, data = result, creator });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentNoApprovedByDepartment(string q, string pageLimit, string page, string param)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentMaintenance oDocumentMaintenance = new DocumentMaintenance();
                oDocumentMaintenance.STATUS = "1";

                if (q != "")
                    oDocumentMaintenance.DEPARTMENT_CODE = '*' + q + '*';
                if (param != "")
                    oDocumentMaintenance.DEPARTMENT_CODE = param;

                int result, pageInt, skip;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 0;
                }

                skip = pageInt * int.Parse(pageLimit);

                IList<DocumentMaintenance> dataList = documentMaintenanceRepo.Search(oDocumentMaintenance, null, db, null, null)
                    .GroupBy(x => new { x.DOCUMENT_CODE }).Select(x => x.FirstOrDefault()).Skip(skip).Take(int.Parse(pageLimit)).ToList();

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.DOCUMENT_CODE, id = data.DOCUMENT_CODE });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public async Task<JsonResult> AddEditAsync(string screenMode, DocumentMaintenance data, string REMARK)
        {
            JsonResult denied = DenyWithoutFunction(string.Equals(screenMode, "ADD", StringComparison.OrdinalIgnoreCase) ? "DOCUMENT-ADD" : "DOCUMENT-EDIT");
            if (denied != null)
            {
                return denied;
            }

            // The department on a new document (new or revision) must be one the user may
            // prepare documents for: own position, or Departments Handled of a PIC (2026-11-17).
            if (string.Equals(screenMode, "ADD", StringComparison.OrdinalIgnoreCase) && data.DEPARTMENT_ID != null
                && !Services.DocumentOrgService.CanUseDepartment(db, GetLoginUsername(), data.DEPARTMENT_ID.Value))
            {
                return Json(new { status = false, message = "You cannot prepare documents for this department. Ask the administrator to add it to your Departments Handled." });
            }

            DBResult result = null;
            string folderName = "/Upload/";
            string webRootPath = Environment.WebRootPath;

            // "MIGRATION" marks rows made by Legacy Document Import only (DocumentAccessService.IsMigrated).
            // A new revision of a migrated document used to inherit it from the Source field.
            // Edit keeps it: editing the migrated row itself must not turn it into a normal document.
            if (string.Equals(screenMode, "ADD", StringComparison.OrdinalIgnoreCase)
                && string.Equals(data.SOURCE?.Trim(), "MIGRATION", StringComparison.OrdinalIgnoreCase)) data.SOURCE = null;

            // Path file lama (sebelum di-overwrite di bawah kalau ada file baru di-upload) -
            // dipakai untuk membersihkan file fisik + cache PDF lama saat file diganti di Edit.
            string previousFilePath = data.FILE_PATH;

            void DeleteCachedPdfFor(string filePath)
            {
                if (filePath == null) return;

                string[] splitCache = filePath.Split("/");
                if (splitCache.Length > 4)
                {
                    string cacheFileName = splitCache[4];
                    string cacheExt = GetFileExtension(cacheFileName);
                    string cachedPdf = DMS.Services.UploadPath.Root + "/Upload/ATTACHMENT/DOCUMENT_TEMP/TEMP_"
                        + cacheFileName.Replace("." + cacheExt, ".pdf");

                    Services.PreviewFileService.DeleteCache(cachedPdf);   // under the cache's lock (2026-11-21)
                }
            }

            // Tanda tangan elektronik pembuat (2026-11-06): wajib saat dokumen baru disimpan
            // oleh pembuatnya sendiri. Kalau yang menyimpan bukan pembuat (dibuatkan orang
            // lain), kotak pembuat dibiarkan kosong - tanda tangan tidak boleh diwakilkan.
            Services.SignatureService.Input creatorSignature = null;
            if (screenMode == "ADD" && string.Equals(GetLoginUsername(), data.DOCUMENT_CREATOR, StringComparison.OrdinalIgnoreCase)
                && !IsUnsignedCategory(data.DOCUMENT_ID))
            {
                creatorSignature = SignatureFromRequest();
                string signatureError = Services.SignatureService.Validate(creatorSignature, Services.SignatureService.ActiveMethod(db));
                if (signatureError != null) return Json(new { status = false, message = signatureError });
            }

            db.Database.BeginTransaction();

            try
            {
                if (Request.Form.Files.Count > 0)
                {
                    IFormFile file = Request.Form.Files[0];

                    // Validasi dini: pastikan konfigurasi template pengesahan tersedia
                    // untuk orientasi sheet file yang di-upload. Tanpa ini, dokumen
                    // tetap tersimpan tapi PDF pengesahannya kosong tanpa peringatan.
                    string templateValidationError = ValidateTemplateConfiguration(file, data.DOCUMENT_ID, out byte[] autoMarkedFile);
                    if (templateValidationError != null)
                    {
                        db.Database.RollbackTransaction();
                        return Json(new { status = false, message = templateValidationError });
                    }

                    MSystem mSystem = mSystemRepo.GetByKey(new MSystem { SYSTEM_TYPE = "UPLOAD_FOLDER", SYSTEM_CODE = "DOCUMENT_TRANSACTION" }, db);

                    string extension = Path.GetExtension(file.FileName);
                    string path = folderName + mSystem.SYSTEM_VALUE.Trim();
                    string pathSave = DMS.Services.UploadPath.Root + folderName + mSystem.SYSTEM_VALUE.Trim();
                    string documentname = data.DOCUMENT_TRANSACTION_NAME;
                    documentname = documentname.Replace(" ", "_").Replace("/", "_");
                    //Save File to Local Storage - a name no other upload has (UploadPath.CreateUniqueFile)
                    string fileName;
                    using (var stream = DMS.Services.UploadPath.CreateUniqueFile(pathSave, documentname, extension, out fileName))
                    {
                        // an old Excel file given its DCS_ markers on upload (2026-12-10)
                        if (autoMarkedFile != null) stream.Write(autoMarkedFile, 0, autoMarkedFile.Length);
                        else file.CopyTo(stream);
                    }

                    data.FILE_PATH = path + fileName;
                }


                if (screenMode == "ADD")
                {
                    result = documentMaintenanceRepo.Insert(data, GetLoginUsername(), db);

                    if (!result.status)
                    {
                        return Json(new { status = false, message = result.message });
                    }

                    if (creatorSignature != null && result.returnId != 0)
                    {
                        string signatureError = SaveSignature(creatorSignature, Services.SignatureService.KindCreator, result.returnId, "");
                        if (signatureError != null)
                        {
                            db.Database.RollbackTransaction();
                            return Json(new { status = false, message = signatureError });
                        }
                    }

                    if (result.returnId != 0)
                    {
                        SendApprovalEmailAsync(result.returnId);
                    }
                }
                else
                {
                    data.STATUS = "0";
                    result = documentMaintenanceRepo.Update(data, GetLoginUsername(), REMARK, db);

                    // Hapus cache PDF lama supaya generate ulang saat dibuka
                    if (result.status)
                    {
                        DeleteCachedPdfFor(data.FILE_PATH);

                        bool fileReplaced = previousFilePath != null && previousFilePath != data.FILE_PATH;
                        if (fileReplaced)
                        {
                            // File lama sudah digantikan file baru dan tidak lagi direferensikan
                            // di DB - bersihkan cache-nya juga plus file fisiknya, supaya tidak
                            // menumpuk jadi sampah permanen di disk (dokumen yang masih
                            // draft/pending belum punya riwayat revisi resmi untuk file ini).
                            DeleteCachedPdfFor(previousFilePath);

                            string oldPhysicalPath = Services.UploadPath.Resolve(webRootPath, previousFilePath);
                            if (System.IO.File.Exists(oldPhysicalPath))
                                System.IO.File.Delete(oldPhysicalPath);
                        }
                    }

                    if (data.DOCUMENT_TRANSACTION_ID != 0)
                    {
                        SendApprovalEmailAsync((int) data.DOCUMENT_TRANSACTION_ID);
                    }
                }

                db.Database.CommitTransaction();
                return Json(result);
            }
            catch (Exception ex)
            {
                db.Database.RollbackTransaction();
                return Json(new { status = false, message = ex.Message });
            }
        }

        public void SendApprovalEmailAsync(int documentTransactionId)
        {
            // not scoped to the login user: after an approver of another department approved, the
            // document was not found and the next approver was never told
            DocumentMaintenance documentMaintenance = documentMaintenanceRepo.Search(
                new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentTransactionId }, null, db, 1, 1).FirstOrDefault();

            if (documentMaintenance != null)
            {
                ApprovalHeader approvalHeader = ApprovalRepo.Instance.GetApprovalHeader((int)documentMaintenance.APPROVAL_ID, db);

                if (approvalHeader != null)
                {
                    IList<ApprovalDetail> approvalDetails = ApprovalRepo.Instance.GetApprovalDetail((int)documentMaintenance.APPROVAL_ID, db, null, null);
                    ApprovalDetail approvalDetail = approvalDetails.Where(x => x.WORKFLOW_SEQ == approvalHeader.CURRENT_SEQ).FirstOrDefault();

                    if (approvalDetail != null)
                    {
                        // an either-of-two step (P4, 2026-11-20) asks the alternate too
                        foreach (User user in Services.NotificationRecipientService.ForApprovalStep(db, approvalDetail))
                        {
                            DateTime date = (DateTime)documentMaintenance.DOCUMENT_DATE;
                            string dateString = date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);

                            MSystem documentTypeSystem = MSystemRepo.Instance.GetByKey(new MSystem { SYSTEM_TYPE = "DOCUMENT_TYPE", SYSTEM_CODE = documentMaintenance.DOCUMENT_TYPE }, db);
                            string documentType = documentTypeSystem != null
                                ? documentMaintenance.DOCUMENT_TYPE + " - " + documentTypeSystem.SYSTEM_VALUE : (documentMaintenance.DOCUMENT_TYPE ?? "-");
                            string documentCategory = string.IsNullOrEmpty(documentMaintenance.CATEGORY_CODE)
                                ? "-" : documentMaintenance.CATEGORY_CODE + " - " + documentMaintenance.DOCUMENT_NAME;
                            string classification = string.IsNullOrEmpty(documentMaintenance.CLASSIFIED_VAL)
                                ? "-" : documentMaintenance.CLASSIFIED + " - " + documentMaintenance.CLASSIFIED_VAL;
                            string proposerUsername = documentMaintenance.DOCUMENT_CREATOR ?? documentMaintenance.CREATED_BY;
                            User proposer = UserRepo.Instance.GetByKey(new User { USERNAME = proposerUsername }, db);

                            List<string> toAddresses = new List<string>();

                            toAddresses.Add(user.EMAIL);

                            IList<MSystem> emailTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "DOCUMENT_APPROVAL_REQUEST_EMAIL_TEMPLATE" }, db, null, null);
                            string subject = emailTemplate.Where(x => x.SYSTEM_CODE == "SUBJECT").First().SYSTEM_VALUE
                                 .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE);
                            string title = emailTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE;
                            string body = emailTemplate.Where(x => x.SYSTEM_CODE == "BODY").First().SYSTEM_VALUE
                                .Replace("{FULL_NAME}", user.FULL_NAME)
                                .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE)
                                .Replace("{DOCUMENT_NAME}", documentMaintenance.DOCUMENT_TRANSACTION_NAME)
                                .Replace("{DOCUMENT_DATE}", dateString)
                                .Replace("{REVISION}", documentMaintenance.REVISION.ToString())
                                .Replace("{DOCUMENT_TYPE}", documentType)
                                .Replace("{DOCUMENT_CATEGORY}", documentCategory)
                                .Replace("{CLASSIFICATION}", classification)
                                .Replace("{PROPOSER}", proposer?.FULL_NAME ?? proposerUsername);
                            string buttonLink = $"{this.Request.Scheme}://{this.Request.Host}{this.Request.PathBase}" + emailTemplate.Where(x => x.SYSTEM_CODE == "BUTTON_LINK").First().SYSTEM_VALUE
                                .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE);

                            if (user.CAN_EMAIL && NotificationSettingRepo.Instance.IsEmailEnabled("DOCUMENT_APPROVAL_REQUEST", db))
                                backgroundJobClient.Enqueue(() => EmailService.SendEmailAsync(toAddresses, subject, title, body, buttonLink));

                            IList<MSystem> notificationTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "DOCUMENT_APPROVAL_REQUEST_NOTIFICATION" }, db, null, null);
                            Notification notification = new Notification
                            {
                                NOTIFICATION_TEXT = notificationTemplate.Where(x => x.SYSTEM_CODE == "TEXT").First().SYSTEM_VALUE
                                .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE)
                                .Replace("{DOCUMENT_NAME}", documentMaintenance.DOCUMENT_TRANSACTION_NAME),
                                NOTIFICATION_TITLE = notificationTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE
                                .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE)
                                .Replace("{DOCUMENT_NAME}", documentMaintenance.DOCUMENT_TRANSACTION_NAME),
                                NOTIFICATION_URL = notificationTemplate.Where(x => x.SYSTEM_CODE == "URL").First().SYSTEM_VALUE
                                .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE),
                                USERNAME = user.USERNAME,
                            };

                            DBResult result = NotificationRepo.Instance.Insert(notification, GetLoginUsername(), db);
                            if (result.status)
                            {
                                _hubContext.Clients.Group(user.USERNAME).SendAsync("ReceiveMessage", "New document approval request, check notification!");
                            }
                        }
                    }
                }
            }
        }

        // Email hasil approval ke pengusul - dikirim di SETIAP tahap (request Hendra
        // 2026-11-04), bukan hanya saat final, supaya pengusul tahu progresnya:
        //   - approve tahap tengah  : "disetujui oleh X (tahap n dari N)" + approver berikutnya
        //   - approve tahap terakhir: kalau masih ada Related Division pending (STATUS 6)
        //                             "menunggu acknowledgment", kalau tidak "Approved"
        //   - reject                : "ditolak oleh X" + remark
        // workflowSeq = tahap yang baru diproses; null kalau dipicu acknowledgment Related
        // Division terakhir (bukan bagian chain approval).
        public void SendApproveRejectEmail(int documentTransactionId, string mode, string remark, int? workflowSeq = null)
        {
            // loginUser null - approver belum tentu satu divisi/department dengan dokumen
            // (lihat catatan di FinalizeApproval), Search ter-scope bisa mengembalikan null.
            DocumentMaintenance documentMaintenance = documentMaintenanceRepo.Search(
                new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentTransactionId }, null, db, 1, 1).FirstOrDefault();

            if (documentMaintenance == null)
            {
                return;
            }

            IList<ApprovalDetail> approvalDetails = documentMaintenance.APPROVAL_ID == null
                ? new List<ApprovalDetail>()
                : approvalRepo.GetApprovalDetail((int)documentMaintenance.APPROVAL_ID, db, null, null);
            int totalStep = approvalDetails.Count > 0 ? approvalDetails.Max(x => x.WORKFLOW_SEQ ?? 0) : 0;
            ApprovalDetail actedDetail = approvalDetails.FirstOrDefault(x => x.WORKFLOW_SEQ == workflowSeq);
            ApprovalDetail nextDetail = approvalDetails.FirstOrDefault(x => x.WORKFLOW_SEQ == workflowSeq + 1);

            User actor = UserRepo.Instance.GetByKey(new User { USERNAME = GetLoginUsername() }, db);
            string actorName = actedDetail?.APPROVER_NAME ?? actor?.FULL_NAME ?? GetLoginUsername();
            string actorPosition = actedDetail?.APPROVER_POSITION;
            string actionBy = string.IsNullOrEmpty(actorPosition) ? actorName : actorName + " (" + actorPosition + ")";
            string stepInfo = workflowSeq != null && totalStep > 0 ? "Step " + workflowSeq + " of " + totalStep : "Completed";

            string heading, message, statusText, statusColor, subjectStatus, judgement, actionLabel;
            string nextApprover = "-";

            if (mode != "approve")
            {
                heading = "Document Rejected";
                message = "Your document has been <strong>rejected by " + Encode(actionBy) + "</strong>. Please review the remark below and revise the document if needed.";
                statusText = "Rejected";
                statusColor = "#B91C1C";
                subjectStatus = "Document Rejected";
                judgement = "DITOLAK oleh " + actorName;
                actionLabel = "Rejected By";
            }
            else if (documentMaintenance.STATUS == "1")
            {
                heading = "Document Approved";
                message = workflowSeq != null
                    ? "Your document has been <strong>fully approved</strong>. The final approval was given by " + Encode(actionBy) + "."
                    : "Your document has been <strong>fully approved</strong> and acknowledged by all related divisions.";
                statusText = "Approved";
                statusColor = "#15803D";
                subjectStatus = "Document Approved";
                judgement = "DISETUJUI (approval selesai)";
                actionLabel = workflowSeq != null ? "Approved By" : "Acknowledged By";
            }
            else if (documentMaintenance.STATUS == "6")
            {
                heading = "Approval Progress";
                message = "Your document has been <strong>approved by " + Encode(actionBy) + "</strong>. All approval steps are complete; the document is now waiting for Related Division acknowledgment.";
                statusText = "Waiting Acknowledgment";
                statusColor = "#C2410C";
                subjectStatus = "Document Approved (" + stepInfo + ")";
                judgement = "DISETUJUI oleh " + actorName + ", menunggu acknowledgment Related Division";
                actionLabel = "Approved By";
                nextApprover = "Related Division Acknowledgment";
            }
            else
            {
                if (nextDetail != null)
                {
                    nextApprover = string.IsNullOrEmpty(nextDetail.APPROVER_POSITION)
                        ? nextDetail.APPROVER_NAME : nextDetail.APPROVER_NAME + " (" + nextDetail.APPROVER_POSITION + ")";
                }

                heading = "Approval Progress";
                message = "Your document has been <strong>approved by " + Encode(actionBy) + "</strong> and is now waiting for the next approval.";
                statusText = "In Progress";
                statusColor = "#C2410C";
                subjectStatus = "Document Approved (" + stepInfo + ")";
                judgement = "DISETUJUI oleh " + actorName + " (tahap " + workflowSeq + " dari " + totalStep + ")";
                actionLabel = "Approved By";
            }

            DateTime date = (DateTime)documentMaintenance.DOCUMENT_DATE;
            string dateString = date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
            MSystem documentTypeSystem = MSystemRepo.Instance.GetByKey(new MSystem { SYSTEM_TYPE = "DOCUMENT_TYPE", SYSTEM_CODE = documentMaintenance.DOCUMENT_TYPE }, db);
            string documentType = documentTypeSystem != null
                ? documentMaintenance.DOCUMENT_TYPE + " - " + documentTypeSystem.SYSTEM_VALUE : (documentMaintenance.DOCUMENT_TYPE ?? "-");
            string documentCategory = string.IsNullOrEmpty(documentMaintenance.CATEGORY_CODE)
                ? "-" : documentMaintenance.CATEGORY_CODE + " - " + documentMaintenance.DOCUMENT_NAME;
            string classification = string.IsNullOrEmpty(documentMaintenance.CLASSIFIED_VAL)
                ? "-" : documentMaintenance.CLASSIFIED + " - " + documentMaintenance.CLASSIFIED_VAL;
            string approvalFlow = BuildApprovalFlowHtml(approvalDetails, mode != "approve");

            // Penerima: pengusul (DOCUMENT_CREATOR) + penginput (CREATED_BY) kalau orangnya beda
            List<User> recipients = Services.NotificationRecipientService.ForUsernames(db,
                documentMaintenance.DOCUMENT_CREATOR, documentMaintenance.CREATED_BY);

            IList<MSystem> emailTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "DOCUMENT_APPROVE_REJECT_EMAIL_TEMPLATE" }, db, null, null);
            IList<MSystem> notificationTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "DOCUMENT_APPROVE_REJECT_NOTIFICATION" }, db, null, null);
            bool emailEnabled = NotificationSettingRepo.Instance.IsEmailEnabled("DOCUMENT_APPROVE_REJECT", db);

            string subject = emailTemplate.Where(x => x.SYSTEM_CODE == "SUBJECT").First().SYSTEM_VALUE
                .Replace("{SUBJECT_STATUS}", subjectStatus)
                .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE);
            string title = emailTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE;
            string buttonLink = $"{this.Request.Scheme}://{this.Request.Host}{this.Request.PathBase}" + emailTemplate.Where(x => x.SYSTEM_CODE == "BUTTON_LINK").First().SYSTEM_VALUE
                .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE);

            foreach (User user in recipients)
            {
                if (emailEnabled && user.CAN_EMAIL)
                {
                    List<string> toAddresses = new List<string> { user.EMAIL };
                    string body = emailTemplate.Where(x => x.SYSTEM_CODE == "BODY").First().SYSTEM_VALUE
                        .Replace("{HEADING}", heading)
                        .Replace("{MESSAGE}", message)
                        .Replace("{FULL_NAME}", Encode(user.FULL_NAME))
                        .Replace("{DOCUMENT_CODE}", Encode(documentMaintenance.DOCUMENT_CODE))
                        .Replace("{DOCUMENT_NAME}", Encode(documentMaintenance.DOCUMENT_TRANSACTION_NAME))
                        .Replace("{DOCUMENT_DATE}", dateString)
                        .Replace("{REVISION}", documentMaintenance.REVISION.ToString())
                        .Replace("{DOCUMENT_TYPE}", Encode(documentType))
                        .Replace("{DOCUMENT_CATEGORY}", Encode(documentCategory))
                        .Replace("{CLASSIFICATION}", Encode(classification))
                        .Replace("{ACTION_LABEL}", actionLabel)
                        .Replace("{ACTION_BY}", Encode(actionBy))
                        .Replace("{STEP_INFO}", stepInfo)
                        .Replace("{NEXT_APPROVER}", Encode(nextApprover))
                        .Replace("{REMARK}", string.IsNullOrWhiteSpace(remark) ? "-" : Encode(remark))
                        .Replace("{STATUS}", statusText)
                        .Replace("{STATUS_COLOR}", statusColor)
                        .Replace("{APPROVAL_FLOW}", approvalFlow);

                    backgroundJobClient.Enqueue(() => EmailService.SendEmailAsync(toAddresses, subject, title, body, buttonLink));
                }

                Notification notification = new Notification
                {
                    NOTIFICATION_TEXT = notificationTemplate.Where(x => x.SYSTEM_CODE == "TEXT").First().SYSTEM_VALUE
                    .Replace("{JUDGEMENT}", judgement)
                    .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE)
                    .Replace("{DOCUMENT_NAME}", documentMaintenance.DOCUMENT_TRANSACTION_NAME),
                    NOTIFICATION_TITLE = notificationTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE
                    .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE)
                    .Replace("{DOCUMENT_NAME}", documentMaintenance.DOCUMENT_TRANSACTION_NAME),
                    NOTIFICATION_URL = notificationTemplate.Where(x => x.SYSTEM_CODE == "URL").First().SYSTEM_VALUE
                    .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE),
                    USERNAME = user.USERNAME,
                };

                DBResult result = NotificationRepo.Instance.Insert(notification, GetLoginUsername(), db);
                if (result.status)
                {
                    _hubContext.Clients.Group(user.USERNAME).SendAsync("ReceiveMessage", "Document approval update, check notification!");
                }
            }

            static string Encode(string value) => System.Net.WebUtility.HtmlEncode(value ?? "-");
        }

        // Daftar seluruh tahap approval (placeholder {APPROVAL_FLOW}) supaya pengusul
        // melihat progres lengkap: siapa yang sudah approve/reject + kapan, siapa yang
        // sedang ditunggu, dan tahap yang belum sampai. Status TB_R_APPROVAL_D:
        // 0 Waiting, 1 Approved, 2 Rejected, 3 Rolled Back. HTML berbasis tabel +
        // style inline agar aman di Outlook.
        private static string BuildApprovalFlowHtml(IList<ApprovalDetail> approvalDetails, bool rejected)
        {
            List<ApprovalDetail> steps = approvalDetails.OrderBy(x => x.WORKFLOW_SEQ).ToList();
            if (steps.Count == 0)
            {
                return "";
            }

            // Tahap yang sedang ditunggu = tahap Waiting pertama (tidak ada kalau dokumen ditolak)
            int? currentSeq = rejected ? null : steps.Where(x => x.STATUS == "0").Select(x => x.WORKFLOW_SEQ).FirstOrDefault();

            System.Text.StringBuilder html = new System.Text.StringBuilder();
            for (int i = 0; i < steps.Count; i++)
            {
                ApprovalDetail step = steps[i];
                string icon, iconColor, statusText, statusColor;
                string actionDate = step.CHANGED_DT?.ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

                switch (step.STATUS)
                {
                    case "1":
                        icon = "&#10003;"; iconColor = "#15803D"; statusText = "Approved"; statusColor = "#15803D";
                        break;
                    case "2":
                        icon = "&#10007;"; iconColor = "#B91C1C"; statusText = "Rejected"; statusColor = "#B91C1C";
                        break;
                    case "3":
                        icon = "&#8634;"; iconColor = "#6B7280"; statusText = "Rolled Back"; statusColor = "#6B7280";
                        break;
                    default:
                        actionDate = null;
                        if (step.WORKFLOW_SEQ == currentSeq)
                        {
                            icon = "&#9679;"; iconColor = "#C2410C"; statusText = "Waiting for Approval"; statusColor = "#C2410C";
                        }
                        else
                        {
                            icon = "&#9675;"; iconColor = "#9CA3AF"; statusText = rejected ? "Not Processed" : "Pending"; statusColor = "#9CA3AF";
                        }
                        break;
                }

                string border = i < steps.Count - 1 ? "border-bottom:1px solid #E3E7ED;" : "";
                string position = string.IsNullOrEmpty(step.APPROVER_POSITION) ? "" : " &middot; " + System.Net.WebUtility.HtmlEncode(step.APPROVER_POSITION);

                html.Append("<tr>")
                    .Append("<td width=\"28\" valign=\"top\" style=\"padding:12px 0;" + border + "font-size:16px;line-height:20px;font-weight:700;color:" + iconColor + "\">" + icon + "</td>")
                    .Append("<td valign=\"top\" style=\"padding:12px 8px 12px 0;" + border + "\">")
                    .Append("<div style=\"font-size:12px;line-height:16px;color:#6B7280\">Step " + step.WORKFLOW_SEQ + position + "</div>")
                    .Append("<div style=\"font-size:15px;line-height:20px;font-weight:600;color:#1F2A37;padding-top:2px\">" + System.Net.WebUtility.HtmlEncode(step.APPROVER_NAME ?? step.APPROVER) + "</div>")
                    .Append("</td>")
                    .Append("<td align=\"right\" valign=\"top\" style=\"padding:12px 0;" + border + "\">")
                    .Append("<div style=\"font-size:13px;line-height:18px;font-weight:600;color:" + statusColor + "\">" + statusText + "</div>")
                    .Append(actionDate == null ? "" : "<div style=\"font-size:12px;line-height:16px;color:#6B7280;padding-top:2px\">" + actionDate + "</div>")
                    .Append("</td>")
                    .Append("</tr>");
            }

            return "<table width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" border=\"0\" role=\"presentation\" style=\"border-collapse:separate;border:1px solid #E3E7ED;border-radius:10px;margin-top:16px\">"
                + "<tr><td style=\"padding:16px 16px 4px 16px\">"
                + "<div style=\"font-size:12px;line-height:16px;font-weight:600;letter-spacing:0.3px;color:#4B5563\">APPROVAL FLOW</div>"
                + "<table width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" border=\"0\" role=\"presentation\" style=\"border-collapse:collapse\">"
                + html
                + "</table></td></tr></table>";
        }

        [HttpPost]
        public JsonResult Delete(DocumentMaintenance data, string path)
        {
            JsonResult denied = DenyWithoutFunction("DOCUMENT-DELETE");
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;
            string webRootPath = Environment.WebRootPath;

            try
            {
                result = documentMaintenanceRepo.Delete(data, GetLoginUsername(), db);

                if (result.status)
                {
                    if (data.FILE_PATH != null)
                    {
                        string pathCheck = Services.UploadPath.Resolve(webRootPath, data.FILE_PATH);
                        //Delete File
                        if (System.IO.File.Exists(pathCheck))
                        {
                            System.IO.File.Delete(pathCheck);
                        }
                    }
                }

                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public IActionResult DownloadReport()
        {
            DocumentMaintenance documentMaintenanceParam = new();
            string webRootPath = Environment.WebRootPath;
            string fileName = @"Document/DocumentMaintenance/DocumentMaintenance-Template.xlsx";
            var memoryStream = new MemoryStream();

            string DOCUMENT_NO = HttpContext.Request.Query["DOCUMENT_CODE"].ToString();
            if (DOCUMENT_NO != "null")
            {
                documentMaintenanceParam.DOCUMENT_CODE = DOCUMENT_NO;
            }

            string DOCUMENT_NAME = HttpContext.Request.Query["DOCUMENT_NAME"].ToString();
            if (DOCUMENT_NAME != "null")
            {
                documentMaintenanceParam.DOCUMENT_NAME = DOCUMENT_NAME;
            }

            string DOCUMENT_YEAR = HttpContext.Request.Query["DOCUMENT_YEAR"].ToString();
            if (DOCUMENT_YEAR != "null")
            {
                documentMaintenanceParam.DOCUMENT_YEAR = DOCUMENT_YEAR;
            }

            IList<DocumentMaintenance> documentMaintenances = documentMaintenanceRepo.Search(documentMaintenanceParam, null, db, null, null);

            var fs = new FileStream(Path.Combine(webRootPath, fileName), FileMode.Open, FileAccess.Read);
            XSSFWorkbook oHSSFWorkbook = new XSSFWorkbook(fs);

            ICellStyle styleContentLeft = CellStyleLeft(oHSSFWorkbook);
            ICellStyle styleContentCenter = CellStyleCenter(oHSSFWorkbook);

            ISheet oISheet = oHSSFWorkbook.GetSheet("Document Data");

            int i = 1;
            int row = 8;
            foreach (DocumentMaintenance item in documentMaintenances)
            {
                IRow oIRow = oISheet.CreateRow(row);
                NPOI.SS.UserModel.ICell oICell = oIRow.CreateCell(0);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(i);
                oICell.CellStyle = styleContentCenter;

                oICell = oIRow.CreateCell(1);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(item.DOCUMENT_CODE);
                oICell.CellStyle = styleContentLeft;

                oICell = oIRow.CreateCell(2);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(item.DOCUMENT_TRANSACTION_NAME);
                oICell.CellStyle = styleContentLeft;

                oICell = oIRow.CreateCell(3);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(item.DIVISION + " - " + item.DIVISION_NAME);
                oICell.CellStyle = styleContentLeft;

                oICell = oIRow.CreateCell(4);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(item.DEPARTMENT_CODE + " - " + item.DEPARTMENT_NAME);
                oICell.CellStyle = styleContentLeft;

                oICell = oIRow.CreateCell(5);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(item.CLASSIFIED_VAL);
                oICell.CellStyle = styleContentLeft;

                oICell = oIRow.CreateCell(6);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(item.STATUS_DISPLAY);
                oICell.CellStyle = styleContentLeft;

                oICell = oIRow.CreateCell(7);
                oICell.SetCellType(CellType.Numeric);
                oICell.SetCellValue(item.REVISION.ToString());
                oICell.CellStyle = styleContentCenter;

                oICell = oIRow.CreateCell(8);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(item.ITEM_CHANGED);
                oICell.CellStyle = styleContentLeft;

                oICell = oIRow.CreateCell(9);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(item.REASON);
                oICell.CellStyle = styleContentLeft;

                oICell = oIRow.CreateCell(10);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(item.REFERENCE_NO);
                oICell.CellStyle = styleContentLeft;

                oICell = oIRow.CreateCell(11);
                oICell.SetCellType(CellType.String);
                oICell.SetCellValue(item.SOURCE);
                oICell.CellStyle = styleContentLeft;

                i++;
                row++;
            }

            oHSSFWorkbook.Write(memoryStream);

            memoryStream.Position = 0;
            return File(memoryStream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "DOCUMENT-MAINTENANCE-" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".xlsx");
        }

        public IActionResult DownloadAttachment(DocumentMaintenance documentMaintenance, string type)
        {
            DBResult result;

            IActionResult fileDenied = FileAccessDenied(db, documentMaintenance.FILE_PATH);
            if (fileDenied != null) return fileDenied;

            // Reference Access is view only (2026-11-18). DownloadDocument of the dashboards
            // redirects here for non-source files, so this one check covers them too.
            if (Services.DocumentAccessService.IsReferenceOnlyFile(db, GetLoginUsername(), documentMaintenance.FILE_PATH))
            {
                Response.StatusCode = 403;
                return Content(PreviewMessagePage("Download is not available", Services.DocumentAccessService.ReferenceOnlyMessage), "text/html; charset=utf-8");
            }

            try
            {
                string webRootPath = Environment.WebRootPath;
                string fullPath = Services.UploadPath.Resolve(webRootPath, documentMaintenance.FILE_PATH);  // path dari request, dibatasi ke folder upload

                // checked before the log, so a missing file is not counted as a download
                if (!System.IO.File.Exists(fullPath)) return DocumentNotFoundPage();

                DocumentLog documentLog = new DocumentLog
                {
                    DOCUMENT_TRANSACTION_ID = documentMaintenance.DOCUMENT_TRANSACTION_ID,
                    LOG_TYPE = "3"
                };

                result = insertDocumentLog(documentLog, type);
                if (!result.status)
                {
                    return DocumentMessagePage("Document cannot be opened", result.message);
                }


                string[] split = documentMaintenance.FILE_PATH.Split("/");
                string fileName = split[4];

                // Source file only for the creator and Document Control; everyone else gets the
                // PDF with its stamps plus UNCONTROLLED COPY (ISO 9001 7.5.3, 2026-11-10). The
                // owner is looked up from the file path, not from the id sent by the browser.
                int? ownerDocumentId = Services.DocumentAccessService.FindDocumentByFile(db, documentMaintenance.FILE_PATH);
                byte[] bytes;
                if (Services.DocumentAccessService.CanDownloadSource(db, GetLoginUsername(), ownerDocumentId))
                {
                    bytes = System.IO.File.ReadAllBytes(fullPath);
                }
                else
                {
                    if (ownerDocumentId != null) documentMaintenance.DOCUMENT_TRANSACTION_ID = ownerDocumentId;
                    result = BuildUncontrolledPdf(webRootPath, fullPath, documentMaintenance, out bytes);
                    if (!result.status)
                    {
                        return Content(PreviewMessagePage("Dokumen tidak dapat diunduh", result.message), "text/html; charset=utf-8");
                    }
                    fileName = System.IO.Path.GetFileNameWithoutExtension(fileName) + ".pdf";
                }

                // Audit trail akses (2026-11-06)
                Services.DocumentAccessLogService.Log(db, HttpContext, Services.DocumentAccessLogService.Download,
                    documentMaintenance.DOCUMENT_TRANSACTION_ID, documentMaintenance.FILE_PATH);

                return File(bytes, "application/force-download", fileName);
            }
            catch (Exception ex)
            {
                Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                return DocumentMessagePage("Document cannot be opened", ex.Message);
            }
        }

        //Original Code
        //public DBResult insertDocumentLog(DocumentLog documentLog, string type)
        //{
        //    DBResult result = documentLogRepo.Insert(documentLog, GetLoginUsername(), db);

        //    if (type != "1")
        //    {
        //        MSystem logType = mSystemRepo.GetByKey(new MSystem { SYSTEM_TYPE = "LOG_TYPE", SYSTEM_CODE = documentLog.LOG_TYPE }, db);
        //        if (logType != null)
        //        {
        //            string logTypeValue = logType.SYSTEM_VALUE + "ed";
        //            IList<User> documentControlAccessUsers = UserRepo.Instance.Search(new User { DOCUMENT_CONTROL_ACCESS = "1" }, db, null, null);
        //            DocumentMaintenance documentMaintenance = documentMaintenanceRepo.Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentLog.DOCUMENT_TRANSACTION_ID }, null, db, 1, 1).FirstOrDefault();

        //            if (documentMaintenance != null)
        //            {
        //                string notifText = "Document " + documentMaintenance.DOCUMENT_CODE + " is " + logTypeValue + " by " + GetLoginUsername();
        //                IList<MSystem> notificationTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "LOG_NOTIFICATION" }, db, null, null);

        //                Notification notification = new Notification
        //                {
        //                    NOTIFICATION_TEXT = notificationTemplate.Where(x => x.SYSTEM_CODE == "TEXT").First().SYSTEM_VALUE
        //                    .Replace("{TEXT}", notifText),
        //                    NOTIFICATION_TITLE = notificationTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE
        //                    .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE),
        //                    NOTIFICATION_URL = notificationTemplate.Where(x => x.SYSTEM_CODE == "URL").First().SYSTEM_VALUE
        //                    .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE),
        //                };

        //                documentControlAccessUsers = documentControlAccessUsers.Where(obj => obj.USERNAME != GetLoginUsername()).ToList();

        //                foreach (User user in documentControlAccessUsers)
        //                {
        //                    notification.USERNAME = user.USERNAME;
        //                    DBResult results = NotificationRepo.Instance.Insert(notification, GetLoginUsername(), db);
        //                    if (results.status)
        //                    {
        //                        _hubContext.Clients.Group(user.USERNAME).SendAsync("ReceiveMessage", notifText);
        //                    }
        //                }
        //            }
        //        }
        //    }

        //    return result;
        //}
        //End Original Code

        //Start custom
        public DBResult insertDocumentLog(DocumentLog documentLog, string type)
        {
            DBResult result = documentLogRepo.Insert(documentLog, GetLoginUsername(), db);

            if (type != "1")
            {
                MSystem logType = mSystemRepo.GetByKey(
                    new MSystem { SYSTEM_TYPE = "LOG_TYPE", SYSTEM_CODE = documentLog.LOG_TYPE }, db);

                if (logType != null)
                {
                    string logTypeValue = logType.SYSTEM_VALUE + "ed";
                    IList<User> documentControlAccessUsers = UserRepo.Instance
                        .Search(new User { DOCUMENT_CONTROL_ACCESS = "1" }, db, null, null);
                    DocumentMaintenance documentMaintenance = documentMaintenanceRepo
                        .Search(new DocumentMaintenance
                        {
                            DOCUMENT_TRANSACTION_ID = documentLog.DOCUMENT_TRANSACTION_ID
                        }, null, db, 1, 1).FirstOrDefault();

                    if (documentMaintenance != null)
                    {
                        string notifText = "Document " + documentMaintenance.DOCUMENT_CODE
                            + " is " + logTypeValue + " by " + GetLoginUsername();

                        IList<MSystem> notificationTemplate = MSystemRepo.Instance
                            .Search(new MSystem { SYSTEM_TYPE = "LOG_NOTIFICATION" }, db, null, null);

                        // ✅ Ganti .First() dengan .FirstOrDefault() + null check
                        var textTemplate = notificationTemplate
                            .FirstOrDefault(x => x.SYSTEM_CODE == "TEXT");
                        var titleTemplate = notificationTemplate
                            .FirstOrDefault(x => x.SYSTEM_CODE == "TITLE");
                        var urlTemplate = notificationTemplate
                            .FirstOrDefault(x => x.SYSTEM_CODE == "URL");

                        // ✅ Lanjut hanya kalau semua template ada
                        if (textTemplate == null || titleTemplate == null || urlTemplate == null)
                            return result;

                        Notification notification = new Notification
                        {
                            NOTIFICATION_TEXT = textTemplate.SYSTEM_VALUE
                                .Replace("{TEXT}", notifText),
                            NOTIFICATION_TITLE = titleTemplate.SYSTEM_VALUE
                                .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE),
                            NOTIFICATION_URL = urlTemplate.SYSTEM_VALUE
                                .Replace("{DOCUMENT_CODE}", documentMaintenance.DOCUMENT_CODE),
                        };

                        // Management System (2026-11-19): the Document Control of this document's system
                        var systemControllers = Services.DocumentAccessService.DocumentControlUsernamesFor(db, documentMaintenance.DOCUMENT_TRANSACTION_ID);
                        documentControlAccessUsers = UserRepo.Instance.Search(new User(), db, null, null)
                            .Where(obj => systemControllers.Contains(obj.USERNAME) && obj.USERNAME != GetLoginUsername()).ToList();

                        foreach (User user in documentControlAccessUsers)
                        {
                            notification.USERNAME = user.USERNAME;
                            DBResult results = NotificationRepo.Instance
                                .Insert(notification, GetLoginUsername(), db);
                            if (results.status)
                            {
                                _hubContext.Clients.Group(user.USERNAME)
                                    .SendAsync("ReceiveMessage", notifText);
                            }
                        }
                    }
                }
            }

            return result;
        }
        //end custom

        // ?view=book (2026-11-18): the book-style viewer shown in the in-page popup of My
        // Documents (two pages side by side, page turns). Every other caller keeps the classic
        // single-page viewer. Same file, same stamps, same print/download deterrents.
        private string PdfPreviewView() =>
            string.Equals(Request.Query["view"], "book", StringComparison.OrdinalIgnoreCase)
                ? "~/Views/Preview/PDFBookPreview.cshtml"
                : "~/Views/Preview/PDFPreview.cshtml";

        /// <summary>
        /// What the document viewer shows next to the number in its header (2026-11-26): status, the
        /// document date, the owning department, the system and the copy the stamps make of it. JSON for
        /// the view, which hands it to the popup around it.
        /// </summary>
        private string BookViewerInfo(int? transactionId, string master, string controlled, string obsolete, bool rejectedByQms = false)
        {
            var r = transactionId == null ? null : Services.OrgChangeService.Query(db, @"
                SELECT D.DOCUMENT_CODE, D.DOCUMENT_TRANSACTION_NAME, D.REVISION, D.DOCUMENT_DATE, D.DEPARTMENT_NAME,
                       ISNULL(D.MGMT_SYSTEM, 'QMS') AS MGMT_SYSTEM, ISNULL(S.SYSTEM_VALUE, D.STATUS) AS STATUS_NAME, D.STATUS
                FROM dbo.TB_R_DOCUMENT D
                LEFT JOIN dbo.TB_M_SYSTEM S ON S.SYSTEM_TYPE = 'DOC_STATUS' AND S.SYSTEM_CODE = D.STATUS
                WHERE D.DOCUMENT_TRANSACTION_ID = @ID", ("@ID", transactionId.Value)).FirstOrDefault();
            string copy = obsolete != null ? "Obsolete"
                : controlled != null && controlled.IndexOf("UNCONTROLLED", StringComparison.OrdinalIgnoreCase) >= 0 ? "Uncontrolled copy"
                : controlled != null ? "Controlled copy"
                : master != null ? "Master" : null;
            return System.Text.Json.JsonSerializer.Serialize(new
            {
                code = r?["DOCUMENT_CODE"] as string,
                name = r?["DOCUMENT_TRANSACTION_NAME"] as string,
                revision = r?["REVISION"] is int rev ? rev : (int?)null,
                status = rejectedByQms ? "Rejected by QMS" : obsolete != null ? "Obsolete" : r?["STATUS_NAME"] as string,
                statusCode = rejectedByQms ? "2" : obsolete != null ? "4" : (r?["STATUS"] as string)?.Trim(),
                date = (r?["DOCUMENT_DATE"] as DateTime?)?.ToString("dd MMM yyyy"),
                department = r?["DEPARTMENT_NAME"] as string,
                system = r?["MGMT_SYSTEM"] as string,
                copy
            });
        }

        // markup = a P4D registration: the viewer shows the QMS markup layer (2026-12-10); who may see
        // or change it is checked by P4DMaintenance/GetMarkup, AddMark and DeleteMark.
        public IActionResult ViewAttachment(DocumentMaintenance documentMaintenance, string type, int? markup = null)
        {
            DBResult result;

            // Hak lihat dokumen (2026-11-10) - sebelum log atau file apa pun disentuh.
            IActionResult fileDenied = FileAccessDenied(db, documentMaintenance.FILE_PATH);
            if (fileDenied != null) return fileDenied;


            try
            {
                string webRootPath = Environment.WebRootPath;
                string fullPath = Services.UploadPath.Resolve(webRootPath, documentMaintenance.FILE_PATH);  // path dari request, dibatasi ke folder upload

                // checked before the log, so a missing file is not counted as a view
                if (!System.IO.File.Exists(fullPath)) return DocumentNotFoundPage();

                DocumentLog documentLog = new DocumentLog
                {
                    DOCUMENT_TRANSACTION_ID = documentMaintenance.DOCUMENT_TRANSACTION_ID,
                    LOG_TYPE = "1"
                };

                result = insertDocumentLog(documentLog, type);
                if (!result.status)
                {
                    return DocumentMessagePage("Document cannot be opened", result.message);
                }


                // Audit trail akses (2026-11-06)
                Services.DocumentAccessLogService.Log(db, HttpContext, Services.DocumentAccessLogService.View,
                    documentMaintenance.DOCUMENT_TRANSACTION_ID, documentMaintenance.FILE_PATH);

                // Obsolete-control (Jul 2026): dokumen yang sudah disupersede tidak lagi
                // punya baris live di TB_R_DOCUMENT (lihat sp_DocumentMaintenance_SupersedeRevision) -
                // kalau tidak ketemu di sana, ini dokumen lama/obsolete. Selalu tampilkan
                // watermark OBSOLETE untuk itu, terlepas dari parameter `type`.
                // loginUser sengaja null - ini cek eksistensi murni, BUKAN pencarian
                // ter-scope divisi/department viewer (Search akan filter berdasarkan
                // TB_M_USER_POS milik loginUser kalau diisi, yang bisa membuat dokumen
                // current dari divisi lain salah dianggap obsolete).
                DocumentMaintenance currentDocument = documentMaintenanceRepo
                    .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentMaintenance.DOCUMENT_TRANSACTION_ID }, null, db, 1, 1)
                    .FirstOrDefault();
                bool isObsolete = currentDocument == null;

                // Stempel gambar MASTER (kiri-atas) dan CONTROLLED COPY / OBSOLETE
                // (tengah-bawah); aturannya di ResolveStamps (2026-11-10).
                var (masterStampPath, controlledCopyStampPath, obsoleteStampPath) =
                    ResolveStamps(webRootPath, currentDocument, isObsolete, type, documentMaintenance.DOCUMENT_TRANSACTION_ID);
                var stampLayout = StampLayoutFor(currentDocument, documentMaintenance);

                // A revision QMS rejected in P4D (2026-12-10): never in force, so ResolveStamps gives it
                // no stamp, and the header says why - from any menu, with or without the markup.
                bool rejectedByQms = RejectedByQms(documentMaintenance.DOCUMENT_TRANSACTION_ID);

                // The approval PDF: the source itself when it is a PDF, otherwise the shared cache
                // TEMP_<name>.pdf, written through DevExpress (fields and signatures) when missing.
                // Concurrency (2026-11-21): every view gets a copy of its own, stamped for this
                // viewer, which is what the browser loads. Before, all viewers shared one
                // TEMP_<name>_wm.pdf rewritten on every request, so two people opening the same
                // document at the same time could get each other's stamp or a half-written file.
                DBResult ensured = CopyApprovalPdf(webRootPath, fullPath, documentMaintenance, "view", out string serveRelative);
                if (!ensured.status && ensured.message == Services.TemplateMarkerService.MissingMarkersMessage)
                {
                    // Tanpa penanda DCS_: tampilkan alasannya, jangan diam-diam membuka
                    // file Excel mentah tanpa pengesahan.
                    return Content(PreviewMessagePage("Dokumen tidak dapat ditampilkan", ensured.message), "text/html; charset=utf-8");
                }
                if (!ensured.status)
                {
                    // Fallback ke Excel viewer kalau convert tetap gagal (Aug 2026).
                    return RedirectToAction("ExcelViewerPreview", new { filePath = documentMaintenance.FILE_PATH });
                }

                if (masterStampPath != null || controlledCopyStampPath != null || obsoleteStampPath != null)
                {
                    string serveFullPath = DMS.Services.UploadPath.Root + serveRelative;
                    AddImageStamps(serveFullPath, serveFullPath, masterStampPath, controlledCopyStampPath, obsoleteStampPath, layout: stampLayout);
                }
                AddDocumentQr(DMS.Services.UploadPath.Root + serveRelative, stampLayout, documentMaintenance.DOCUMENT_TRANSACTION_ID);

                // the reading viewer (2026-11-26) shows status, date, owner and the copy it is in its header
                ViewData["DocInfo"] = BookViewerInfo(documentMaintenance.DOCUMENT_TRANSACTION_ID, masterStampPath, controlledCopyStampPath, obsoleteStampPath, rejectedByQms);
                ViewData["Title"] = "Document Preview";
                // a new file name per request, so the browser never serves an older copy from its cache
                ViewData["FilePath"] = serveRelative;
                if (markup > 0) ViewData["MarkupCtrlId"] = markup;
                return View(PdfPreviewView());
            }
            catch (Exception ex)
            {
                Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                return DocumentMessagePage("Document cannot be opened", ex.Message);
            }
        }

        // Contoh integrasi DevExpress.AspNetCore.Spreadsheet: tampilkan file Excel
        // apa adanya di browser (bukan hasil convert ke PDF). filePath = path relatif
        // terhadap wwwroot, sama seperti yang dipakai ViewAttachment.
        [HttpGet]
        public IActionResult SpreadsheetPreview(string filePath)
        {
            IActionResult fileDenied = FileAccessDenied(db, filePath) ?? SourceFileDenied(filePath);
            if (fileDenied != null) return fileDenied;

            string webRootPath = Environment.WebRootPath;
            string fullPath = Services.UploadPath.Resolve(webRootPath, filePath);  // dibatasi ke folder upload

            if (!System.IO.File.Exists(fullPath))
            {
                return DocumentNotFoundPage();
            }

            ViewData["Title"] = "Spreadsheet Preview";
            ViewData["PhysicalPath"] = fullPath;
            ViewData["WorkDirectory"] = System.IO.Path.Combine(DMS.Services.UploadPath.Root, "Upload", "ATTACHMENT", "DOCUMENT_TEMP");

            return View("~/Views/Preview/SpreadsheetPreview.cshtml");
        }

        // Handler wajib untuk widget Spreadsheet (DocumentRequestHandlerUrl) -
        // dipanggil widget via AJAX untuk operasi dokumen (buka/print/dll).
        [AcceptVerbs("GET", "POST")]
        public IActionResult SpreadsheetRequest()
        {
            return DevExpress.AspNetCore.Spreadsheet.SpreadsheetRequestProcessor.GetResponse(HttpContext);
        }

        // Viewer Excel pakai library pihak ketiga yang sudah ter-bundle di
        // wwwroot/lib/spreadsheet-viewer/ (Views/Preview/ExcelPreview.cshtml).
        // filePath = path relatif terhadap wwwroot, sama seperti ViewAttachment/PDFPreview.
        [HttpGet]
        public IActionResult ExcelViewerPreview(string filePath)
        {
            IActionResult fileDenied = FileAccessDenied(db, filePath) ?? SourceFileDenied(filePath);
            if (fileDenied != null) return fileDenied;

            string webRootPath = Environment.WebRootPath;
            string fullPath = Services.UploadPath.Resolve(webRootPath, filePath);  // dibatasi ke folder upload

            if (!System.IO.File.Exists(fullPath))
            {
                return DocumentNotFoundPage();
            }

            // Bundled spreadsheet-viewer JS lib cuma paham format OOXML (.xlsx) -
            // file .xls lama (binary/HSSF) gagal dibuka dengan error "Sorry, this
            // workbook file format is not supported yet." Convert dulu ke .xlsx
            // pakai DevExpress Spreadsheet Document API (library yang sama dipakai
            // ConvertToPdf untuk baca .xls), hasilnya di-cache di DOCUMENT_TEMP
            // seperti pola cache PDF yang sudah ada di ViewAttachment.
            string extension = GetFileExtension(System.IO.Path.GetFileName(fullPath));
            if (extension != null && extension.Equals("xls", StringComparison.OrdinalIgnoreCase))
            {
                string convertedRelative = "/Upload/ATTACHMENT/DOCUMENT_TEMP/TEMP_"
                    + System.IO.Path.GetFileNameWithoutExtension(fullPath) + ".xlsx";
                string convertedFullPath = DMS.Services.UploadPath.Root + convertedRelative;

                if (!System.IO.File.Exists(convertedFullPath))
                {
                    using (var workbook = new DevExpress.Spreadsheet.Workbook())
                    {
                        workbook.LoadDocument(fullPath);
                        workbook.SaveDocument(convertedFullPath, DevExpress.Spreadsheet.DocumentFormat.Xlsx);
                    }
                }

                filePath = convertedRelative;
            }

            ViewData["Title"] = "Excel Viewer Preview";
            ViewData["FilePath"] = filePath;

            return View("~/Views/Preview/ExcelPreview.cshtml");
        }

        public class CustomFontResolver : IFontResolver
        {
            public byte[] GetFont(string faceName)
            {
                // In this example, we assume Arial font is in the Windows Fonts directory
                string fontFilePath = @"C:\Windows\Fonts\arial.ttf";

                // Read the font file and return the font data
                return System.IO.File.ReadAllBytes(fontFilePath);
            }

            public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic)
            {
                // For simplicity, we'll assume Arial is always regular, and styles are based on parameters
                return new FontResolverInfo("Arial", isBold, isItalic);
            }
        }

        public void AddWatermark(string inputFilePath, string outputFilePath, string watermarkText)
        {
            if (PdfSharp.Fonts.GlobalFontSettings.FontResolver is not CustomFontResolver)
            {
                PdfSharp.Fonts.GlobalFontSettings.FontResolver = new CustomFontResolver();
            }
            // Open the PDF document in modify mode
            PdfDocument document = PdfReader.Open(inputFilePath, PdfDocumentOpenMode.Modify);
            document.Version = 17;
            // Iterate through each page and add the watermark
            foreach (PdfPage page in document.Pages)
            {
                // Variation 1: Draw a watermark as a text string.

                // Get an XGraphics object for drawing beneath the existing content.
                var gfx = XGraphics.FromPdfPage(page);

                // Get the size (in points) of the text.
                XFont font = new XFont("Arial", 50);
                var size = gfx.MeasureString(watermarkText, font);

                // Define a rotation transformation at the center of the page.
                gfx.TranslateTransform(page.Width / 2, page.Height / 2);
                gfx.RotateTransform(-Math.Atan(page.Height / page.Width) * 180 / Math.PI);
                gfx.TranslateTransform(-page.Width / 2, -page.Height / 2);

                // Create a string format.
                var format = new XStringFormat();
                format.Alignment = XStringAlignment.Near;
                format.LineAlignment = XLineAlignment.Near;

                // Create a dimmed red brush.
                XBrush brush = new XSolidBrush(XColor.FromArgb(128, 255, 0, 0));

                // Draw the string.
                gfx.DrawString(watermarkText, font, brush,
                    new XPoint((page.Width - size.Width) / 2, (page.Height - size.Height) / 2),
                    format);
            }

            // Save the modified document to the output file
            document.Save(outputFilePath);
        }

        // Stempel gambar di pojok kanan-bawah tiap halaman (luar footer), sesuai
        // Posisi sesuai contoh stempel fisik asli (request user 2026-08-10):
        // MASTER (02_MASTER.png) di pojok KIRI-ATAS, menindih area header/title
        // block dokumen. CONTROLLED COPY (03_CONTROLLED_COPY.png) di TENGAH-BAWAH
        // halaman. Beda dari AddWatermark: ini gambar asli (opacity penuh, kayak
        // stempel tinta beneran), bukan teks transparan diagonal.
        //
        // OBSOLETE (01_OBSOLETE.png) pakai slot POSISI YANG SAMA dengan CONTROLLED
        // COPY (tengah-bawah) - menggantikan, bukan menumpuk. Dokumen obsolete
        // tidak pernah berstatus approved/published sekaligus (lihat pemanggil),
        // jadi controlledCopyImage dan obsoleteImage tidak akan pernah dua-duanya
        // terisi di saat bersamaan.
        //
        // uncontrolledNote (2026-11-10): draw an UNCONTROLLED COPY stamp in the bottom slot.
        // Ignored when the bottom slot already has an image. Since 2026-11-12 the stamp image
        // goes on alone (no text); the note is only used by the text fallback when the
        // 04_UNCONTROLLED_COPY image is missing.
        //
        // Stamp images (2026-11-11, Hendra): 01_OBSOLETE, 02_MASTER, 03_CONTROLLED_COPY and
        // 04_UNCONTROLLED_COPY in wwwroot/images replace the old cap_*.png. They are about 5:1,
        //
        // Stamp Layout (2026-11-11, Hendra): position and size come from the layout of the
        // document's category (Master Data > Stamp Layout), per page orientation. A null layout
        // uses the global one.
        public void AddImageStamps(string inputFilePath, string outputFilePath, string masterImagePath, string controlledCopyImagePath, string obsoleteImagePath = null, string uncontrolledNote = null, string uncontrolledImagePath = null, Services.StampLayoutService.Layout layout = null)
        {
            if (uncontrolledNote != null && PdfSharp.Fonts.GlobalFontSettings.FontResolver is not CustomFontResolver)
                PdfSharp.Fonts.GlobalFontSettings.FontResolver = new CustomFontResolver();

            layout ??= Services.StampLayoutService.ForCategory(db, null);
            string bottomType = controlledCopyImagePath != null ? Services.StampLayoutService.Controlled : Services.StampLayoutService.Obsolete;

            PdfDocument document = PdfReader.Open(inputFilePath, PdfDocumentOpenMode.Modify);
            document.Version = 17;

            XImage masterImage = masterImagePath != null && System.IO.File.Exists(masterImagePath)
                ? XImage.FromFile(masterImagePath) : null;
            XImage controlledCopyImage = controlledCopyImagePath != null && System.IO.File.Exists(controlledCopyImagePath)
                ? XImage.FromFile(controlledCopyImagePath) : null;
            XImage obsoleteImage = obsoleteImagePath != null && System.IO.File.Exists(obsoleteImagePath)
                ? XImage.FromFile(obsoleteImagePath) : null;
            XImage uncontrolledImage = uncontrolledNote != null && uncontrolledImagePath != null && System.IO.File.Exists(uncontrolledImagePath)
                ? XImage.FromFile(uncontrolledImagePath) : null;
            XImage bottomImage = controlledCopyImage ?? obsoleteImage;

            try
            {
                int pageNo = 0;
                foreach (PdfPage page in document.Pages)
                {
                    pageNo++;
                    using XGraphics gfx = XGraphics.FromPdfPage(page);
                    double pageWidth = page.Width.Point, pageHeight = page.Height.Point;

                    if (masterImage != null)
                    {
                        layout.Draw(gfx, Services.StampLayoutService.Master, pageWidth, pageHeight, masterImage, pageNo);
                    }

                    if (bottomImage != null)
                    {
                        layout.Draw(gfx, bottomType, pageWidth, pageHeight, bottomImage, pageNo);
                    }
                    else if (uncontrolledImage != null)
                    {
                        // The stamp image only, no text under it (Hendra 2026-11-12).
                        layout.Draw(gfx, Services.StampLayoutService.Uncontrolled, pageWidth, pageHeight, uncontrolledImage, pageNo);
                    }
                    else if (uncontrolledNote != null)
                    {
                        DrawUncontrolledStamp(gfx, page, StampMargin, uncontrolledNote);
                    }
                }

                document.Save(outputFilePath);
            }
            finally
            {
                masterImage?.Dispose();
                controlledCopyImage?.Dispose();
                obsoleteImage?.Dispose();
                uncontrolledImage?.Dispose();
            }
        }

        // Stamp images in wwwroot (2026-11-11) and their size on the page.
        private const string StampObsoleteImage = "/images/01_OBSOLETE.png";
        private const string StampMasterImage = "/images/02_MASTER.png";
        private const string StampControlledCopyImage = "/images/03_CONTROLLED_COPY.png";
        private const string StampUncontrolledCopyImage = "/images/04_UNCONTROLLED_COPY.png";
        // Margin of the text-only UNCONTROLLED COPY fallback (stamp image missing).
        private const double StampMargin = 20;

        // Image height / width, for StampLayoutService.Layout.Place.
        private static double Aspect(XImage image) => (double)image.PixelHeight / image.PixelWidth;

        // Red of the stamps, for the note lines under CONTROLLED / UNCONTROLLED COPY.
        private static XBrush StampNoteBrush() => new XSolidBrush(XColor.FromArgb(220, 198, 40, 40));

        // ---------- Document QR code (request Hendra 2026-11-27, Services/DocumentQrService) ----------

        // Link in the QR of a document revision (copyNo: numbered controlled copy).
        private string DocumentQrUrl(string documentCode, int? revision, int? copyNo = null) =>
            !Services.DocumentQrService.Enabled || string.IsNullOrWhiteSpace(documentCode) ? null
                : Services.DocumentQrService.Url(Services.DocumentQrService.BaseUrl(db, Request), documentCode, revision, copyNo);

        // Puts the QR on every page of a stamped PDF. Never stops the document from opening.
        private void AddDocumentQr(string pdfPath, Services.StampLayoutService.Layout layout, string documentCode, int? revision, int? copyNo = null)
        {
            try
            {
                string url = DocumentQrUrl(documentCode, revision, copyNo);
                if (url != null && System.IO.File.Exists(pdfPath)) Services.DocumentQrService.Stamp(pdfPath, layout, url);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Document QR not added: " + ex.Message);
            }
        }

        // Same, for a revision known by its transaction id: live in TB_R_DOCUMENT, or obsolete in
        // TB_R_DOCUMENT_HISTORY.
        private void AddDocumentQr(string pdfPath, Services.StampLayoutService.Layout layout, int? documentTransactionId)
        {
            if (documentTransactionId == null || !Services.DocumentQrService.Enabled) return;
            try
            {
                var row = Services.OrgChangeService.Query(db, @"
                    SELECT TOP 1 DOCUMENT_CODE, REVISION FROM (
                        SELECT DOCUMENT_CODE, REVISION, 0 AS SRC, 0 AS ORD FROM dbo.TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @ID
                        UNION ALL
                        SELECT DOCUMENT_CODE, REVISION, 1, DOCUMENT_HISTORY_ID FROM dbo.TB_R_DOCUMENT_HISTORY WHERE DOCUMENT_TRANSACTION_ID = @ID
                    ) X ORDER BY SRC, ORD DESC", ("@ID", documentTransactionId.Value)).FirstOrDefault();
                if (row == null) return;
                AddDocumentQr(pdfPath, layout, row["DOCUMENT_CODE"] as string,
                    row["REVISION"] == null || row["REVISION"] == DBNull.Value ? null : Convert.ToInt32(row["REVISION"]));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Document QR not added: " + ex.Message);
            }
        }

        // Layout of a document: the positions fixed on its revision at Accept in Document
        // Registration (first given row that has them), else the category of the first row that
        // has one (current revision first, then the requested row), else global.
        private Services.StampLayoutService.Layout StampLayoutFor(params DocumentMaintenance[] documents)
        {
            int? categoryId = documents.FirstOrDefault(d => d?.DOCUMENT_ID != null)?.DOCUMENT_ID;
            foreach (DocumentMaintenance d in documents)
            {
                if (d?.DOCUMENT_TRANSACTION_ID == null) continue;
                if (Services.StampLayoutService.HasDocument(db, d.DOCUMENT_TRANSACTION_ID.Value, d.REVISION ?? 0))
                    return Services.StampLayoutService.ForDocument(db, categoryId, d.DOCUMENT_TRANSACTION_ID, d.REVISION);
            }
            return Services.StampLayoutService.ForCategory(db, categoryId);
        }

        /// <summary>
        /// Tulis field pengesahan (data dokumen, nama/tanda tangan creator &amp;
        /// approver) langsung lewat DevExpress Spreadsheet API, lalu export ke PDF
        /// dari workbook yang sama di memory - satu session, tanpa simpan-ke-file
        /// lalu baca-ulang pakai library lain.
        ///
        /// Sebelumnya field-field ini ditulis pakai NPOI, disimpan ke .xlsx, baru
        /// file itu dibaca lagi oleh DevExpress untuk di-export ke PDF. Ternyata
        /// kombinasi itu punya bug nyata: NPOI menulis ulang struktur XML file
        /// dengan caranya sendiri (beda dari cara Excel/SharePoint aslinya), dan
        /// untuk workbook kompleks (banyak sheet, ada yang hidden) itu bisa
        /// menghasilkan file yang DevExpress gagal hitung halamannya sama sekali
        /// (PDF 0 halaman, tampil blank di viewer) - padahal file aslinya normal
        /// dan DevExpress sendiri baik-baik saja membacanya. Dibuktikan lewat
        /// reproduksi terisolasi (Aug 2026): bahkan NPOI load+save TANPA modifikasi
        /// apa pun sudah cukup memicu bug ini. Redesign ini menghilangkan celah
        /// itu total karena tidak ada lagi serialisasi lewat NPOI di alur ini.
        /// </summary>
        public DBResult GeneratePengesahanPdf(string webRootPath, string filePath, DocumentMaintenance documentMaintenanceParam, string outputPdfPath)
        {
            try
            {
                DocumentMaintenance documentMaintenance = documentMaintenanceRepo
                    .Search(documentMaintenanceParam, null, db, 1, 1)
                    .FirstOrDefault();

                if (documentMaintenance == null)
                {
                    documentMaintenance = documentMaintenanceRepo
                        .SearchHistoryToMaintenance(documentMaintenanceParam, GetLoginUsername(), db, 1, 1)
                        .FirstOrDefault();
                }

                if (documentMaintenance == null) return new DBResult(false, "Document not found");

                // Level 4 (Checksheet / Form): dicetak persis seperti file yang diupload -
                // tanpa isian data dokumen maupun tanda tangan (keputusan Hendra 2026-11-09).
                if (IsUnsignedCategory(documentMaintenance.DOCUMENT_ID))
                {
                    string formPath = Services.UploadPath.Resolve(webRootPath, filePath);
                    if (formPath == null || !System.IO.File.Exists(formPath)) return new DBResult(false, "File Not Found");

                    using (var formWorkbook = new DevExpress.Spreadsheet.Workbook())
                    {
                        formWorkbook.LoadDocument(formPath);
                        formWorkbook.Calculate();
                        formWorkbook.ExportToPdf(outputPdfPath);
                    }
                    using (PdfDocument formCheck = PdfReader.Open(outputPdfPath, PdfDocumentOpenMode.InformationOnly))
                    {
                        if (formCheck.PageCount == 0)
                        {
                            System.IO.File.Delete(outputPdfPath);
                            return new DBResult(false, "PDF conversion produced no pages.");
                        }
                    }
                    return new DBResult(true, "File Converted");
                }

                IList<ApprovalDetail> approvalDetails =
                    approvalRepo.GetApprovalDetail((int)documentMaintenance.APPROVAL_ID, db, null, null);

                // Kotak tanda tangan pertama (type2Index==0, "Dibuat Oleh") SELALU
                // menampilkan si pembuat dokumen (documentMaintenance.CREATED_BY),
                // lepas dari apa isi WORKFLOW_SEQ=1 di TB_R_APPROVAL_D. Normalnya
                // WORKFLOW_SEQ=1 memang milik si pembuat sendiri (auto-approved oleh
                // sp_WorkflowDoc_Create saat @DOCUMENT_CREATOR = @APPROVER) sehingga
                // kotak-kotak approver berikutnya (index>=1) aman mulai mencari dari
                // WORKFLOW_SEQ+1. TAPI kalau posisi "Dibuat Oleh" di konfigurasi
                // workflow (TB_M_WORKFLOW_DOC_D) tidak cocok dengan posisi pembuat
                // aslinya (mis. dokumen Pedoman/Prosedur level tinggi yang justru
                // dibuat oleh Staff biasa), WORKFLOW_SEQ=1 jadi approver SUNGGUHAN
                // yang berbeda dari pembuat - kalau tetap dilewati, approver itu sama
                // sekali tidak pernah muncul di PDF (bug ditemukan 2026-08-18: dokumen
                // Pedoman, Division Head approve WORKFLOW_SEQ=1 tapi tidak tercetak).
                // Deteksi kondisinya dengan cek langsung ke data approval, bukan
                // menduga dari LABEL (LABEL "Dibuat Oleh" bisa menempel ke approver
                // manapun kalau workflow-nya salah pasang).
                bool creatorAutoApprovedSeq1 = approvalDetails.Any(x =>
                    x.WORKFLOW_SEQ == 1 && string.Equals(x.APPROVER, documentMaintenance.CREATED_BY, StringComparison.OrdinalIgnoreCase));
                int approverSeqOffset = creatorAutoApprovedSeq1 ? 1 : 0;

                string fullPath = Services.UploadPath.Resolve(webRootPath, filePath);  // dibatasi ke folder upload

                IList<ExcelTemplateMaster> excelTemplateMasters = documentMasterRepo
                    .SearchTemplate(new ExcelTemplateMaster { DOCUMENT_ID = documentMaintenance.DOCUMENT_ID }, db);

                // Cek "konfigurasi tidak ada" dipindah ke SETELAH workbook dibuka (lihat
                // dcsMarkerMode di bawah) - file yang sudah berpenanda DCS_ tidak butuh
                // baris TB_M_EXCEL_TEMPLATE sama sekali.

                // Kalau pembuat dokumen KEBETULAN punya jabatan yang juga punya box
                // sendiri (mis. Dept Head bikin dokumen Pedoman, dan template PDM
                // punya box khusus "DEPT. HEAD"), tanda tangannya dipindah SEPENUHNYA
                // ke box jabatan itu, bukan ke box "PIC" generik - box PIC cuma dipakai
                // kalau jabatan pembuat memang tidak punya box khusus (mis. Staff biasa)
                // (request Hendra 2026-08-18).
                User creator = UserRepo.Instance.GetByKey(new User { USERNAME = documentMaintenance.CREATED_BY }, db);
                int? creatorPositionId = creator?.POSITION_ID;
                bool creatorHasSpecificBox = creatorPositionId != null && excelTemplateMasters.Any(t =>
                    t.TYPE == 2 && "DIGITAL_SIGN".Equals(t.FIELD_NAME) &&
                    t.TARGET_POSITION_ID != null && t.TARGET_POSITION_ID != -1 &&
                    t.TARGET_POSITION_ID == creatorPositionId);

                // Template Excel EIS (5) & SOE (6) TIDAK punya baris terpisah untuk nama
                // approver di blok tanda tangan (dicek langsung ke file .xls-nya
                // 2026-08-16) - beda dari template lain (mis. IK/SOP) yang punya. Baris
                // "nama" pada template ini ikut ter-merge jadi satu sel bersama kotak
                // gambar tanda tangan, sehingga kalau tetap dipaksa ditulis, teksnya
                // ke-squeeze mepet ke baris jabatan di bawahnya (dilaporkan user, lihat
                // review PDF pengesahan EIS). Diputuskan (keputusan Hendra) untuk
                // template gaya ini cukup tampilkan tanda tangan + jabatan saja, TANPA
                // nama - sesuai desain asli template kosongnya.
                bool skipApproverNameText = documentMaintenance.DOCUMENT_ID == 5 || documentMaintenance.DOCUMENT_ID == 6;

                // Template PDM (Pedoman) & PRO (Prosedur) - cukup tanda tangan + Nama yang
                // tercetak di kotak "Lembar Pengesahan", baris jabatan di bawahnya TIDAK
                // perlu (request Hendra 2026-08-18, diperluas ke PRO 2026-08-19 - awalnya
                // cuma PDM yang diminta, tapi Level 2 PRO pakai template & box layout yang
                // sama persis jadi harus konsisten). Tipe lain tetap tampilkan jabatan
                // seperti biasa, tidak berubah.
                //
                // EIS (5) & SOE (6) juga ditambahkan ke sini (dilaporkan user 2026-08-27,
                // hasil cetak EIS) - baris "DEPT. HEAD/SECTION HEAD/STAFF" di bawah kotak
                // tanda tangan template ini SUDAH teks statis bawaan template, jadi tulisan
                // jabatan (user.POSITION_NAME) yang ditulis kode di baris +2 cuma jadi
                // duplikat kecil menempel di bawahnya, bukan mengisi kotak yang kosong.
                bool skipApproverPositionText = documentMaintenance.DOCUMENT_ID == 1 || documentMaintenance.DOCUMENT_ID == 2
                    || documentMaintenance.DOCUMENT_ID == 5 || documentMaintenance.DOCUMENT_ID == 6;

                // Field yang HANYA boleh ditulis di COVER sheet (sheetPosition=0) -
                // sheet lain sudah punya formula =COVER!xxx sehingga otomatis update.
                var coverOnlyFields = new HashSet<string>
                {
                    "DOCUMENT_CODE",
                    "DOCUMENT_TRANSACTION_NAME",
                    "DOCUMENT_REVISION_0_DATE",
                    "REVISION",
                    "DOCUMENT_DATE"
                };

                using (var workbook = new DevExpress.Spreadsheet.Workbook())
                {
                    workbook.LoadDocument(fullPath);

                    // Mode penanda DCS_ (opsi B, keputusan Hendra 2026-11-06): kalau file
                    // punya Named Range berawalan "DCS_", posisi seluruh field pengesahan
                    // dibaca dari penanda di file itu sendiri dan TB_M_EXCEL_TEMPLATE
                    // diabaikan untuk file ini. Penanda ikut terbawa ke setiap dokumen
                    // yang dibuat dari template, jadi dokumen dari template lama (tanpa
                    // penanda -> jalur ROW/COL lama di bawah) dan template baru (berpenanda)
                    // sama-sama tercetak benar walau tata letaknya berbeda. File tanpa
                    // penanda DCS_ tidak lagi diam-diam memakai ROW/COL (keputusan Hendra
                    // 2026-11-09) - hanya SPR yang masih lewat jalur ROW/COL di bawah.
                    bool dcsMarkerMode = Services.TemplateMarkerService.HasMarkers(workbook);
                    if (!dcsMarkerMode && Services.TemplateMarkerService.RequiresMarkers(documentMaintenance.DOCUMENT_ID))
                        return new DBResult(false, Services.TemplateMarkerService.MissingMarkersMessage);
                    if (!dcsMarkerMode && excelTemplateMasters.Count == 0)
                        return new DBResult(false, "Excel template configuration not found for this document type");

                    int sheetPosition = 0;
                    int selectedSheetPosition = 0;

                    foreach (DevExpress.Spreadsheet.Worksheet sheet in workbook.Worksheets)
                    {
                        DevExpress.Spreadsheet.WorksheetPrintOptions printOptions = sheet.PrintOptions;
                        int orientation = sheet.ActiveView.Orientation == DevExpress.Spreadsheet.PageOrientation.Landscape ? 1 : 0;

                        // Paksa print area selalu pas di 1 halaman - posisi field
                        // pengesahan (ROW/COL di TB_M_EXCEL_TEMPLATE) mengasumsikan
                        // layout satu halaman. DIKECUALIKAN untuk SPR (DOCUMENT_ID=15,
                        // request Hendra 2026-08-21) - template ini sudah didesain untuk
                        // ukuran kertasnya sendiri (di-cek: page setup file SPR memang
                        // sudah pas, bukan perlu di-shrink), dan pemaksaan fit-1-halaman
                        // ini yang bikin previewnya "pecah"/distorsi (isi ke-squeeze).
                        // Aman dilepas khusus SPR karena semua kotak tanda tangannya
                        // (WriteSprSignatureSection & WriteRelatedDivisionSection) pakai
                        // referensi SEL (row/col index), bukan koordinat piksel halaman -
                        // jadi tidak bergantung pada skala/pagination cetak.
                        if (documentMaintenance.DOCUMENT_ID != 15)
                        {
                            printOptions.FitToWidth = 1;
                            printOptions.FitToHeight = 1;
                            printOptions.FitToPage = true;
                        }

                        // Mode penanda: jalur ROW/COL di bawah dikosongkan (loop-nya jadi
                        // no-op), semua field ditulis oleh DcsWriteMarkedFields.
                        IList<ExcelTemplateMaster> excelTemplateMastersBySheet = dcsMarkerMode
                            ? new List<ExcelTemplateMaster>()
                            : excelTemplateMasters.Where(x => x.SHEET_ORIENTATION == orientation).ToList();

                        if (dcsMarkerMode)
                        {
                            DcsWriteMarkedFields(workbook, sheet, documentMaintenance, approvalDetails, creator, approverSeqOffset, webRootPath);
                        }

                        bool hasSheetPositionCheck = excelTemplateMastersBySheet.Any(x => x.CHECK_SHEET_POSITION == 1);
                        if (hasSheetPositionCheck)
                        {
                            bool sheetPositionMatched = excelTemplateMastersBySheet.Any(x => x.SHEET_POSITION == sheetPosition);
                            if (sheetPositionMatched)
                                selectedSheetPosition = sheetPosition;

                            excelTemplateMastersBySheet = excelTemplateMastersBySheet
                                .Where(x => x.SHEET_POSITION == selectedSheetPosition)
                                .ToList();
                        }

                        var type2Templates = excelTemplateMastersBySheet
                         .Where(x => x.TYPE == 2 && x.FIELD_NAME.Equals("DIGITAL_SIGN"))
                         .OrderBy(x => x.TEMPLATE_ID)
                         .ToList();

                        // Marker berbasis Excel Named Range (pilot 2026-08-16, baru dipasang
                        // di EIS.xls) - kalau sheet yang diupload sudah punya named range
                        // SIGN_DISETUJUI/DIPERIKSA/DIBUAT & TITLE_..., posisinya dipakai
                        // langsung (tidak lagi bergantung ke angka ROW/COL/MERGE_CELL_ROW/COL
                        // di TB_M_EXCEL_TEMPLATE yang gampang basi kalau baris/kolom digeser).
                        // Kalau named range tidak ada (semua template lain untuk saat ini),
                        // otomatis jatuh balik ke mekanisme ROW/COL lama - tidak ada perubahan
                        // perilaku untuk tipe dokumen selain EIS.
                        // Pemetaan kolom->kotak pakai URUTAN (kiri ke kanan = Disetujui/
                        // Diperiksa/Dibuat), bukan angka kolom hardcode, supaya otomatis
                        // berlaku juga kalau template lain menyusul dikasih named range.
                        Dictionary<int, string> signBoxKeyByCol = new Dictionary<int, string>();
                        if (type2Templates.Count > 1)
                        {
                            string[] boxKeysLeftToRight = { "DISETUJUI", "DIPERIKSA", "DIBUAT" };
                            var sortedByCol = type2Templates.OrderBy(x => x.COL).ToList();
                            for (int i = 0; i < sortedByCol.Count && i < boxKeysLeftToRight.Length; i++)
                            {
                                signBoxKeyByCol[(int)sortedByCol[i].COL] = boxKeysLeftToRight[i];
                            }
                        }

                        // Kalau konfigurasi template cuma py 1 baris DIGITAL_SIGN (jalur fallback
                        // lama - mis. orientasi landscape EIS/SOE yang belum lengkap), kode lama
                        // menghitung posisi 3 kotak via WORKFLOW_SEQ (1=Dibuat/creator,
                        // 2=Diperiksa, 3=Disetujui - urutan ini yang dipakai matematika
                        // colIndex sebelumnya). Dipetakan ke nama marker yang sama supaya
                        // marker tetap dipakai walau lewat jalur fallback ini (2026-08-16,
                        // ditemukan lewat pengujian geser baris - jalur ini sebelumnya
                        // sama sekali tidak tersentuh marker karena hanya dicek saat
                        // type2Templates.Count > 1).
                        string BoxKeyBySeqFallback(int? workflowSeq) => workflowSeq switch
                        {
                            1 => "DIBUAT",
                            2 => "DIPERIKSA",
                            3 => "DISETUJUI",
                            _ => null
                        };

                        string ResolveBoxKey(int col, int? workflowSeqForFallback) => type2Templates.Count > 1
                            ? (signBoxKeyByCol.TryGetValue(col, out string bk) ? bk : null)
                            : BoxKeyBySeqFallback(workflowSeqForFallback);

                        // Safety-net: kalau nama named range ADA tapi range-nya sudah rusak
                        // (mis. jadi #REF! karena baris/kolom target dihapus, bukan digeser),
                        // DevExpress bisa melempar exception saat .Range diakses. Daripada
                        // seluruh generate PDF gagal (fallback ke ExcelViewerPreview), marker
                        // yang rusak dianggap tidak ada supaya jalur ROW/COL lama yang jalan.
                        DevExpress.Spreadsheet.DefinedName GetValidDefinedName(string name)
                        {
                            DevExpress.Spreadsheet.DefinedName dn = sheet.DefinedNames.GetDefinedName(name);
                            if (dn == null) return null;
                            try
                            {
                                DevExpress.Spreadsheet.CellRange range = dn.Range;
                                if (range == null) return null;
                                int touch = range.TopRowIndex + range.LeftColumnIndex;
                                return dn;
                            }
                            catch
                            {
                                return null;
                            }
                        }

                        DevExpress.Spreadsheet.DefinedName GetSignMarker(int col, int? workflowSeqForFallback = null)
                        {
                            string boxKey = ResolveBoxKey(col, workflowSeqForFallback);
                            return boxKey != null ? GetValidDefinedName("SIGN_" + boxKey) : null;
                        }

                        // NAME_x - baris nama approver (dipisah dari TITLE_x karena template
                        // gaya IK/SOP/OPL/ACU punya baris nama TERSENDIRI di antara gambar
                        // tanda tangan dan baris jabatan; EIS/SOE tidak, makanya file itu
                        // tidak dikasih named range ini - GetNameMarker otomatis balik null
                        // dan jalur lama (skipApproverNameText / ROW manual) yang jalan).
                        DevExpress.Spreadsheet.DefinedName GetNameMarker(int col, int? workflowSeqForFallback = null)
                        {
                            string boxKey = ResolveBoxKey(col, workflowSeqForFallback);
                            return boxKey != null ? GetValidDefinedName("NAME_" + boxKey) : null;
                        }

                        DevExpress.Spreadsheet.DefinedName GetTitleMarker(int col, int? workflowSeqForFallback = null)
                        {
                            string boxKey = ResolveBoxKey(col, workflowSeqForFallback);
                            return boxKey != null ? GetValidDefinedName("TITLE_" + boxKey) : null;
                        }

                        int type2Index = 0;

                        foreach (ExcelTemplateMaster template in excelTemplateMastersBySheet)
                        {
                            if (coverOnlyFields.Contains(template.FIELD_NAME) && sheetPosition != 0)
                            {
                                continue;
                            }

                            if (template.TYPE == 1)
                            {
                                PropertyInfo propertyInfo = documentMaintenance.GetType().GetProperty(template.FIELD_NAME);

                                if (propertyInfo == null) continue;

                                object propValue = propertyInfo.GetValue(documentMaintenance);
                                if (propValue == null) continue;

                                DevExpress.Spreadsheet.DefinedName fieldMarker = GetValidDefinedName(template.FIELD_NAME);
                                DevExpress.Spreadsheet.Cell targetCell = fieldMarker != null
                                    ? sheet[fieldMarker.Range.TopRowIndex, fieldMarker.Range.LeftColumnIndex]
                                    : sheet[(int)template.ROW, (int)template.COL];
                                targetCell = DxResolveMergeAnchor(targetCell);

                                DxSetCellValueBlackFont(targetCell, propValue.ToString());
                            }

                            if (template.TYPE == 2)
                            {
                                int targetSheet = template.SHEET_POSITION ?? 0;
                                if (targetSheet != sheetPosition) continue;

                                if (approvalDetails.Count == 0) continue;
                                if (!template.FIELD_NAME.Equals("DIGITAL_SIGN")) continue;

                                // Approver dipetakan ke kotak berdasarkan WORKFLOW_SEQ, bukan
                                // urutan iterasi — supaya langkah yang dilewati saat pembuatan
                                // workflow (mis. section tanpa Section Head) menyisakan
                                // kotaknya kosong.
                                //
                                // TAPI kalau box ini punya TARGET_POSITION_ID (template
                                // PDM/PRO - box-nya punya caption jabatan spesifik seperti
                                // "MIN. DIV. HEAD" yang tercetak di file), pemetaannya beda:
                                // dicocokkan ke JABATAN ASLI approver, bukan urutan approval-nya
                                // - supaya approver yang jabatannya "Div. Head" selalu masuk
                                // kotak Div. Head walau kebetulan dia yang approve duluan
                                // (request Hendra 2026-08-18, kasus divhead.itd approve sebagai
                                // langkah pertama Level 1 tapi harus tercetak di kotak Div.
                                // Head, bukan kotak pertama/"Dept. Head"). -1 = kotak generik
                                // untuk approver TERAKHIR dalam chain apapun jabatannya (mis.
                                // "Disetujui Oleh" - bisa EO, bisa Direktur, tergantung level).
                                IList<ApprovalDetail> targetApprovers;
                                if (template.TARGET_POSITION_ID == -1)
                                {
                                    ApprovalDetail lastApprover = approvalDetails.OrderByDescending(x => x.WORKFLOW_SEQ).FirstOrDefault();
                                    targetApprovers = lastApprover != null ? new List<ApprovalDetail> { lastApprover } : new List<ApprovalDetail>();
                                }
                                else if (template.TARGET_POSITION_ID != null)
                                {
                                    int wantedPositionId = (int)template.TARGET_POSITION_ID;
                                    targetApprovers = approvalDetails.Where(x =>
                                    {
                                        User approverUser = UserRepo.Instance.GetByKey(new User { USERNAME = x.APPROVER }, db);
                                        return approverUser != null && approverUser.POSITION_ID == wantedPositionId;
                                    }).ToList();
                                }
                                else
                                {
                                    targetApprovers = type2Templates.Count > 1
                                        ? approvalDetails.Where(x => x.WORKFLOW_SEQ == type2Index + approverSeqOffset).ToList()
                                        : approvalDetails.OrderBy(x => x.WORKFLOW_SEQ).ToList();
                                }

                                // Menulis info pembuat dokumen (nama/jabatan/tanda tangan,
                                // selalu tanpa syarat STATUS - beda dari approver biasa yang
                                // hanya tercetak tanda tangannya kalau sudah Approved) ke box
                                // manapun yang diberikan - dipakai baik untuk box "PIC" generik
                                // maupun box jabatan spesifik kalau ternyata pembuatnya
                                // kebetulan punya jabatan itu (lihat creatorHasSpecificBox).
                                void WriteCreatorIntoBox(ExcelTemplateMaster boxTemplate)
                                {
                                    if (creator == null) return;

                                    int creatorCol = (int)boxTemplate.COL;
                                    DevExpress.Spreadsheet.DefinedName creatorSignMarker = GetSignMarker(creatorCol, 1);
                                    DevExpress.Spreadsheet.DefinedName creatorNameMarker = GetNameMarker(creatorCol, 1);
                                    DevExpress.Spreadsheet.DefinedName creatorTitleMarker = GetTitleMarker(creatorCol, 1);

                                    // Kotak pakai 2 baris: baris tepat di bawah gambar tanda
                                    // tangan (+1) nampilin NAMA LENGKAP, baris berikutnya (+2)
                                    // nampilin POSISI - baris +2 ini di template sering sudah
                                    // ada teks contoh lama yang nempel dari waktu template
                                    // dibuat (mis. "Jayadi", "Santika"), jadi ditimpa langsung
                                    // (request user 2026-08-10).
                                    int creatorNameRow = creatorNameMarker != null
                                        ? creatorNameMarker.Range.TopRowIndex
                                        : (int)boxTemplate.ROW + (int)boxTemplate.MERGE_CELL_ROW + 1;
                                    int creatorNameCol = creatorNameMarker != null
                                        ? creatorNameMarker.Range.LeftColumnIndex
                                        : creatorCol;
                                    int creatorNameMergeCol = creatorNameMarker != null
                                        ? creatorNameMarker.Range.ColumnCount
                                        : (int)boxTemplate.MERGE_CELL_COL;
                                    int creatorPositionRow = (int)boxTemplate.ROW + (int)boxTemplate.MERGE_CELL_ROW + 2;

                                    if (!skipApproverNameText)
                                    {
                                        // Pakai DxWriteNameCellSafely (bukan tulis langsung ke
                                        // anchor marker) karena NAME_x sengaja menunjuk ke
                                        // sebagian dari merged cell yang SAMA dengan gambar
                                        // tanda tangan (mis. IK/SOP/OPL/ACU) - kalau ditulis
                                        // langsung akan gagal/nggak nempel, jadi tetap perlu
                                        // dialihkan ke anchor merge itu.
                                        DxWriteNameCellSafely(sheet, creatorNameRow, creatorNameCol, creatorNameMergeCol, Services.UserDocumentName.Of(db, creator));
                                    }

                                    if (!skipApproverPositionText)
                                    {
                                        if (creatorTitleMarker != null)
                                        {
                                            DxSetCellValueBlackFontBottomAligned(
                                                sheet[creatorTitleMarker.Range.TopRowIndex, creatorTitleMarker.Range.LeftColumnIndex],
                                                creator.POSITION_NAME);
                                        }
                                        else
                                        {
                                            DxWriteNameCellSafely(sheet, creatorPositionRow, creatorCol, (int)boxTemplate.MERGE_CELL_COL, creator.POSITION_NAME);
                                        }
                                    }

                                    // Tanda tangan elektronik pembuat (2026-11-06), menggantikan gambar SIGNATURE_PATH
                                    string creatorSignPath = SignatureImage(documentMaintenance.DOCUMENT_TRANSACTION_ID, Services.SignatureService.KindCreator, "");
                                    if (creatorSignPath != null)
                                    {
                                        if (System.IO.File.Exists(creatorSignPath))
                                        {
                                            if (creatorSignMarker != null)
                                            {
                                                DxAddPicture(sheet, creatorSignPath, creatorSignMarker.Range);
                                            }
                                            else
                                            {
                                                int creatorRowStart = (int)boxTemplate.ROW + 1;
                                                DxAddPicture(sheet, creatorSignPath, creatorRowStart, creatorCol, (int)boxTemplate.MERGE_CELL_COL, (int)boxTemplate.MERGE_CELL_ROW);
                                            }
                                        }
                                    }
                                }

                                if (type2Templates.Count > 1 && type2Index == 0)
                                {
                                    // Box "PIC" generik cuma dipakai kalau jabatan pembuat TIDAK
                                    // punya box khusus sendiri di template ini - kalau punya
                                    // (lihat creatorHasSpecificBox), box PIC dibiarkan kosong,
                                    // tanda tangannya dipindah sepenuhnya ke box jabatan itu
                                    // (request Hendra 2026-08-18).
                                    if (!creatorHasSpecificBox)
                                    {
                                        WriteCreatorIntoBox(template);
                                    }
                                    type2Index++;
                                    continue;
                                }

                                // Box jabatan spesifik ini kebetulan cocok dengan jabatan asli
                                // si pembuat dokumen - tampilkan info pembuat di sini (bukan di
                                // box PIC), bukan approver dari TB_R_APPROVAL_D.
                                if (creatorHasSpecificBox && template.TARGET_POSITION_ID == creatorPositionId)
                                {
                                    WriteCreatorIntoBox(template);
                                    type2Index++;
                                    continue;
                                }

                                if (!targetApprovers.Any())
                                {
                                    type2Index++;
                                    continue;
                                }

                                foreach (ApprovalDetail approvalDetail in targetApprovers)
                                {
                                    int colIndex = (int)template.COL;
                                    if (type2Templates.Count == 1 && approvalDetail.WORKFLOW_SEQ != null)
                                    {
                                        colIndex -= ((int)approvalDetail.WORKFLOW_SEQ - 1) * (int)template.MERGE_CELL_COL;
                                    }

                                    User user = UserRepo.Instance.GetByKey(
                                        new User { USERNAME = approvalDetail.APPROVER }, db);

                                    if (user == null)
                                    {
                                        continue;
                                    }

                                    // Pakai DxWriteNameCellSafely supaya kalau baris ini ternyata
                                    // masih di dalam merged region gambar tanda tangan, value-nya
                                    // dialihkan ke cell anchor merge itu.
                                    // Baris posisi (+2) di template sering sudah ada teks contoh
                                    // lama yang nempel dari waktu template dibuat (mis. "Imbrianto
                                    // K", "Santika"), jadi ditimpa langsung dengan posisi approver
                                    // yang sebenarnya - sama seperti kotak "Dibuat Oleh".
                                    int positionRowIndex = (int)template.ROW + (int)template.MERGE_CELL_ROW + 2;
                                    DevExpress.Spreadsheet.DefinedName approverSignMarker = GetSignMarker(colIndex, (int?)approvalDetail.WORKFLOW_SEQ);
                                    DevExpress.Spreadsheet.DefinedName approverNameMarker = GetNameMarker(colIndex, (int?)approvalDetail.WORKFLOW_SEQ);
                                    DevExpress.Spreadsheet.DefinedName approverTitleMarker = GetTitleMarker(colIndex, (int?)approvalDetail.WORKFLOW_SEQ);

                                    int nameRowIndex = approverNameMarker != null
                                        ? approverNameMarker.Range.TopRowIndex
                                        : (int)template.ROW + (int)template.MERGE_CELL_ROW + 1;
                                    int nameColIndex = approverNameMarker != null
                                        ? approverNameMarker.Range.LeftColumnIndex
                                        : colIndex;
                                    int nameMergeColIndex = approverNameMarker != null
                                        ? approverNameMarker.Range.ColumnCount
                                        : (int)template.MERGE_CELL_COL;

                                    if (!skipApproverNameText)
                                    {
                                        DxWriteNameCellSafely(sheet, nameRowIndex, nameColIndex, nameMergeColIndex, Services.UserDocumentName.Of(db, user));
                                    }

                                    if (!skipApproverPositionText)
                                    {
                                        if (approverTitleMarker != null)
                                        {
                                            DxSetCellValueBlackFontBottomAligned(
                                                sheet[approverTitleMarker.Range.TopRowIndex, approverTitleMarker.Range.LeftColumnIndex],
                                                user.POSITION_NAME);
                                        }
                                        else
                                        {
                                            DxWriteNameCellSafely(sheet, positionRowIndex, colIndex, (int)template.MERGE_CELL_COL, user.POSITION_NAME);
                                        }
                                    }

                                    if ("1".Equals(approvalDetail.STATUS))
                                    {
                                        // Tanda tangan elektronik approver (2026-11-06), menggantikan gambar SIGNATURE_PATH
                                        string signFullPath = SignatureImage(documentMaintenance.DOCUMENT_TRANSACTION_ID,
                                            Services.SignatureService.KindApproval, approvalDetail.APPROVAL_DETAIL_ID?.ToString());
                                        if (signFullPath != null && System.IO.File.Exists(signFullPath))
                                        {
                                            if (approverSignMarker != null)
                                            {
                                                DxAddPicture(sheet, signFullPath, approverSignMarker.Range);
                                            }
                                            else
                                            {
                                                int signRowStart = (int)template.ROW + 1;
                                                DxAddPicture(sheet, signFullPath, signRowStart, colIndex, (int)template.MERGE_CELL_COL, (int)template.MERGE_CELL_ROW);
                                            }
                                        }
                                    }
                                }

                                type2Index++;
                            }

                            if (template.TYPE == 3)
                            {
                                DevExpress.Spreadsheet.DefinedName dateMarker = GetValidDefinedName(template.FIELD_NAME);
                                DevExpress.Spreadsheet.Cell dateCell = dateMarker != null
                                    ? sheet[dateMarker.Range.TopRowIndex, dateMarker.Range.LeftColumnIndex]
                                    : sheet[(int)template.ROW, (int)template.COL];
                                dateCell = DxResolveMergeAnchor(dateCell);

                                DxSetCellValueBlackFont(dateCell, "-"); // default

                                if (template.FIELD_NAME.Equals("DOCUMENT_REVISION_0_DATE"))
                                {
                                    PropertyInfo propertyInfo = documentMaintenance.GetType()
                                        .GetProperty(template.FIELD_NAME);
                                    if (propertyInfo == null) continue;
                                    object propValue = propertyInfo.GetValue(documentMaintenance);
                                    if (propValue == null) continue;

                                    string formattedDate = ParseAndFormatDate(propValue.ToString());
                                    DxSetCellValueBlackFont(dateCell, formattedDate);
                                }

                                if (template.FIELD_NAME.Equals("DOCUMENT_DATE"))
                                {
                                    // "Tanggal Dikeluarkan" - tanggal terbit dokumen ini, harus
                                    // selalu tampil berapa pun REVISION-nya (termasuk revisi 0,
                                    // dokumen pertama kali terbit). Sebelumnya ada syarat
                                    // "revisionValue != 0" yang malah menyembunyikan tanggal
                                    // ini justru di revisi 0 - salah tempat, dihapus (dilaporkan
                                    // user 2026-08-27, header SIPOCOR kosong).
                                    PropertyInfo propertyInfo = documentMaintenance.GetType().GetProperty(template.FIELD_NAME);
                                    if (propertyInfo == null) continue;

                                    object propValue = propertyInfo.GetValue(documentMaintenance);
                                    if (propValue == null) continue;

                                    string formattedDate = ParseAndFormatDate(propValue.ToString());
                                    DxSetCellValueBlackFont(dateCell, formattedDate);
                                }
                            }
                        }

                        // Kotak tanda tangan Disetujui/Diperiksa/Dibuat & Fitur "Divisi
                        // Terkait" - khusus SPR (SIPOCOR) Level 2, sheet Cover saja
                        // (sheetPosition 0). Bukan bagian TB_M_EXCEL_TEMPLATE biasa -
                        // yang pertama karena mekanisme generik cuma dukung 3 kotak
                        // (lihat WriteSprSignatureSection), yang kedua karena butuh N
                        // baris dinamis per divisi terkait (request Hendra 2026-08-20,
                        // signature section menyusul 2026-08-21).
                        if (documentMaintenance.DOCUMENT_ID == 15 && sheetPosition == 0)
                        {
                            WriteSprSignatureSection(sheet, approvalDetails, creator, webRootPath, documentMaintenance.DOCUMENT_TRANSACTION_ID);
                            WriteRelatedDivisionSection(sheet, documentMaintenance, webRootPath);
                        }

                        // Fitur "Divisi Terkait" untuk tipe non-SPR yang templatenya punya
                        // sheet "LEMBAR MENGETAHUI" sendiri (PDM/PRO, dicek 2026-08-26 -
                        // request Hendra: kotak tanda tangan Mengetahui belum pernah terisi
                        // sama sekali di sheet ini). Dipicu lewat NAMA sheet (bukan
                        // DOCUMENT_ID seperti SPR di atas) supaya otomatis ikut jalan untuk
                        // tipe Level 2 lain di masa depan yang kebetulan pakai sheet dengan
                        // nama+layout sama persis - lihat WriteLembarMengetahuiSection.
                        if ("LEMBAR MENGETAHUI".Equals(sheet.Name?.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            WriteLembarMengetahuiSection(sheet, documentMaintenance, webRootPath);
                        }

                        sheetPosition++;
                    }

                    // DevExpress menghitung ulang formula (termasuk lintas-sheet, mis.
                    // "=COVER!H5") sendiri saat export - tidak perlu "flatten to values"
                    // manual seperti dulu (itu workaround khusus LibreOffice headless
                    // yang tidak selalu recalculate).
                    workbook.Calculate();

                    workbook.ExportToPdf(outputPdfPath);
                }

                // Safety-net yang sama seperti ConvertToPdf: pastikan hasilnya benar-benar
                // punya halaman sebelum dianggap sukses.
                using (PdfDocument checkDoc = PdfReader.Open(outputPdfPath, PdfDocumentOpenMode.InformationOnly))
                {
                    if (checkDoc.PageCount == 0)
                    {
                        System.IO.File.Delete(outputPdfPath);
                        return new DBResult(false, "PDF conversion produced no pages.");
                    }
                }

                return new DBResult(true, "File Converted");
            }
            catch (Exception ex)
            {
                return new DBResult(false, ex.Message);
            }
        }

        /// <summary>
        /// The document PDF as an uncontrolled copy: the approval PDF (cached TEMP_ file, made
        /// when missing), OBSOLETE when superseded, and UNCONTROLLED COPY with who
        /// downloaded it and when. Built in a private temp file, so concurrent views and downloads
        /// never share it.
        /// </summary>
        private DBResult BuildUncontrolledPdf(string webRootPath, string sourceFullPath, DocumentMaintenance documentMaintenance, out byte[] bytes, bool withMaster = false)
        {
            bytes = null;
            DBResult ensured = EnsureApprovalPdf(webRootPath, sourceFullPath, documentMaintenance, out string basePdf);
            if (!ensured.status) return ensured;

            DocumentMaintenance currentDocument = documentMaintenanceRepo
                .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentMaintenance.DOCUMENT_TRANSACTION_ID }, null, db, 1, 1)
                .FirstOrDefault();
            // No viewer type: no CONTROLLED COPY. MASTER only on an obsolete revision, or when
            // Document Control downloads it from Download PDF (withMaster, Hendra 2026-11-25).
            var (obsoleteMaster, _, obsoleteStamp) = ResolveStamps(webRootPath, currentDocument, currentDocument == null, null,
                documentMaintenance.DOCUMENT_TRANSACTION_ID);
            string masterStamp = obsoleteMaster
                ?? (withMaster && currentDocument != null && HasMasterCopy(currentDocument) ? webRootPath + StampMasterImage : null);

            string note = "This document is not controlled by the QMS - Document Control";

            string tempPdf = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DCS_" + Guid.NewGuid().ToString("N") + ".pdf");
            try
            {
                System.IO.File.Copy(basePdf, tempPdf);
                var layout = StampLayoutFor(currentDocument, documentMaintenance);
                AddImageStamps(tempPdf, tempPdf, masterStamp, null, obsoleteStamp, note, webRootPath + StampUncontrolledCopyImage, layout);
                AddDocumentQr(tempPdf, layout, documentMaintenance.DOCUMENT_TRANSACTION_ID);
                bytes = System.IO.File.ReadAllBytes(tempPdf);
                return new DBResult(true, "OK");
            }
            finally
            {
                if (System.IO.File.Exists(tempPdf)) System.IO.File.Delete(tempPdf);
            }
        }

        /// <summary>
        /// The approval PDF without any stamp, for the stamp position dialog in Document
        /// Registration (Stamp Layout stage 2). Document Control with P4D-STAMPLAYOUT only.
        /// </summary>
        [HttpGet]
        public IActionResult StampLayoutSource(int documentTransactionId)
        {
            string username = GetLoginUsername();
            if (string.IsNullOrEmpty(username)) return Unauthorized();
            bool hasFunction = HttpContext.Session.GetString("functionList")?.Contains("P4D-STAMPLAYOUT") == true;
            if (!hasFunction || !Services.DocumentAccessService.IsDocumentControlFor(db, username, documentTransactionId)) return Forbid();

            try
            {
                DocumentMaintenance document = documentMaintenanceRepo
                    .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentTransactionId }, null, db, 1, 1)
                    .FirstOrDefault();
                if (document == null || string.IsNullOrEmpty(document.FILE_PATH)) return NotFound();

                string webRootPath = Environment.WebRootPath;
                string fullPath = Services.UploadPath.Resolve(webRootPath, document.FILE_PATH);
                if (!System.IO.File.Exists(fullPath)) return NotFound();

                DBResult ensured = EnsureApprovalPdf(webRootPath, fullPath, document, out string basePdf);
                if (!ensured.status) return StatusCode(500, ensured.message);

                Services.DocumentAccessLogService.Log(db, HttpContext, Services.DocumentAccessLogService.View,
                    document.DOCUMENT_TRANSACTION_ID, document.FILE_PATH);

                return File(System.IO.File.ReadAllBytes(basePdf), "application/pdf");
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        /// <summary>
        /// Print Document of an approved Print Request line (request Hendra 2026-11-10, replaces
        /// the PrintTrack desktop app). Document Control only. Returns one PDF with COPY_QTY
        /// copies of the approval PDF, each stamped CONTROLLED COPY with "Copy n of N", the request
        /// number and who printed it. A line prints once; a reprint needs a reason
        /// (sp_CopyRequest_WebPrint). Posted from a form into a new tab.
        /// </summary>
        [HttpPost]
        public IActionResult PrintControlledCopy(int requestId, int requestDetailId, string reprintReason)
        {
            const string title = "Dokumen tidak dapat dicetak";
            string username = GetLoginUsername();
            if (string.IsNullOrEmpty(username)) return Redirect("/Auth/Login");
            if (!Services.DocumentAccessService.IsDocumentControl(db, username))
                return Content(PreviewMessagePage(title, "Print Document hanya untuk Document Control (QMS)."), "text/html; charset=utf-8");

            try
            {
                CopyRequest header = CopyRequestRepo.Instance.GetByKey(new CopyRequest { REQUEST_ID = requestId }, db);
                CopyRequestDetail line = header == null ? null : CopyRequestRepo.Instance
                    .SearchDetail(new CopyRequestDetail { REQUEST_ID = requestId }, db, null, null)
                    .FirstOrDefault(d => d.REQUEST_DETAIL_ID == requestDetailId);
                if (line == null)
                    return Content(PreviewMessagePage(title, "Baris Print Request tidak ditemukan."), "text/html; charset=utf-8");
                if (header.STATUS != "2")
                    return Content(PreviewMessagePage(title, "Print Request ini belum disetujui QMS."), "text/html; charset=utf-8");
                // Management System (2026-11-19): only the Document Control of the document's system prints it
                if (!Services.DocumentAccessService.IsDocumentControlFor(db, username, line.DOCUMENT_TRANSACTION_ID))
                    return Content(PreviewMessagePage(title, "Dokumen ini dicetak oleh Document Control sistem manajemennya."), "text/html; charset=utf-8");

                bool isReprint = line.PRINT_STATUS == "1";
                if (isReprint && string.IsNullOrWhiteSpace(reprintReason))
                    return Content(PreviewMessagePage(title, "Dokumen ini sudah pernah dicetak. Isi alasan untuk mencetak ulang."), "text/html; charset=utf-8");

                // Only the revision that was requested, and only while it is still current.
                DocumentMaintenance document = documentMaintenanceRepo
                    .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = line.DOCUMENT_TRANSACTION_ID }, null, db, 1, 1)
                    .FirstOrDefault();
                if (document == null || (line.REVISION_NO != null && document.REVISION != line.REVISION_NO))
                    return Content(PreviewMessagePage(title, "Dokumen ini sudah direvisi. Ajukan Print Request baru untuk revisi terbaru."), "text/html; charset=utf-8");
                if (document.STATUS != "1" && document.STATUS != "5")
                    return Content(PreviewMessagePage(title, "Dokumen ini belum berstatus Approved."), "text/html; charset=utf-8");

                string webRootPath = Environment.WebRootPath;
                string fullPath = Services.UploadPath.Resolve(webRootPath, document.FILE_PATH);
                if (!System.IO.File.Exists(fullPath))
                    return Content(PreviewMessagePage(title, "File dokumen tidak ditemukan."), "text/html; charset=utf-8");

                DBResult ensured = EnsureApprovalPdf(webRootPath, fullPath, document, out string basePdf);
                if (!ensured.status)
                    return Content(PreviewMessagePage(title, ensured.message), "text/html; charset=utf-8");

                int copies = Math.Max(1, line.COPY_QTY ?? 1);
                string note = (header.REQUEST_NO ?? "") + " · Printed by " + username + " on " + DateTime.Now.ToString("dd MMM yyyy HH:mm")
                    + (isReprint ? " · REPRINT" : "");
                // A controlled copy is a copy of the master: MASTER too, like Download PDF (Hendra 2026-11-25).
                // Stamped on a private copy - basePdf is the shared cache.
                byte[] bytes;
                int pageCount;
                string masteredPdf = null;
                try
                {
                    string sourcePdf = basePdf;
                    if (HasMasterCopy(document))
                    {
                        masteredPdf = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DCS_" + Guid.NewGuid().ToString("N") + ".pdf");
                        System.IO.File.Copy(basePdf, masteredPdf);
                        AddImageStamps(masteredPdf, masteredPdf, webRootPath + StampMasterImage, null, layout: StampLayoutFor(document));
                        sourcePdf = masteredPdf;
                    }
                    bytes = BuildControlledCopies(sourcePdf, webRootPath + StampControlledCopyImage, copies, note, StampLayoutFor(document), out pageCount,
                        DocumentQrUrl(document.DOCUMENT_CODE, document.REVISION));
                }
                finally
                {
                    if (masteredPdf != null && System.IO.File.Exists(masteredPdf)) System.IO.File.Delete(masteredPdf);
                }

                // Recorded only once the PDF exists, so a failed render never locks the line.
                DBResult recorded = CopyRequestRepo.Instance.WebPrint(requestDetailId, pageCount, isReprint ? reprintReason.Trim() : null, username, db);
                if (!recorded.status)
                    return Content(PreviewMessagePage(title, recorded.message.Replace("ERROR: ", "")), "text/html; charset=utf-8");

                Services.DocumentAccessLogService.Log(db, HttpContext, Services.DocumentAccessLogService.Print,
                    document.DOCUMENT_TRANSACTION_ID, document.FILE_PATH, copies: copies);

                return File(bytes, "application/pdf");
            }
            catch (Exception ex)
            {
                return Content(PreviewMessagePage(title, ex.Message), "text/html; charset=utf-8");
            }
        }

        /// <summary>
        /// Download PDF from Document Control (request Hendra 2026-11-11, ISO 9001 7.5.3). The
        /// approval PDF of the current revision with the stamp of the chosen purpose:
        /// <list type="bullet">
        /// <item>MASTER: archive copy, MASTER stamp. Only once QMS has received the
        /// registration or the document is Published (same rule as ResolveStamps).</item>
        /// <item>CONTROLLED: CONTROLLED COPY with the next copy number of this revision and the
        /// recipient, recorded in TB_R_DOCUMENT_EXPORT.</item>
        /// <item>UNCONTROLLED: reference / audit / external, same PDF as DownloadAttachment
        /// gives to other users.</item>
        /// </list>
        /// Access follows the role function DOCUMENTCONTROLDASHBOARD-EXPORTPDF. Only Approved or
        /// Published documents. Posted from a form into a new tab.
        /// </summary>
        [HttpPost]
        public IActionResult ExportPdf(int documentTransactionId, string purpose, string recipient, string notes)
        {
            const string title = "Dokumen tidak dapat diunduh";
            string username = GetLoginUsername();
            if (string.IsNullOrEmpty(username)) return Redirect("/Auth/Login");
            if (!Services.DocumentAccessService.HasFunction(HttpContext, Services.DocumentExportService.FunctionId))
                return Content(PreviewMessagePage(title, "Anda tidak punya akses Download PDF."), "text/html; charset=utf-8");

            purpose = (purpose ?? "").Trim().ToUpperInvariant();
            recipient = string.IsNullOrWhiteSpace(recipient) ? null : recipient.Trim();
            notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            if (!Services.DocumentExportService.IsPurpose(purpose))
                return Content(PreviewMessagePage(title, "Pilih tujuan unduhan."), "text/html; charset=utf-8");

            if (purpose == Services.DocumentExportService.Controlled && recipient == null)
                return Content(PreviewMessagePage(title, "Controlled Copy wajib diisi penerimanya."), "text/html; charset=utf-8");
            if (recipient?.Length > 200 || notes?.Length > 500)
                return Content(PreviewMessagePage(title, "Penerima maksimal 200 karakter dan catatan maksimal 500 karakter."), "text/html; charset=utf-8");

            try
            {
                // Current revision only: the dashboard lists TB_R_DOCUMENT, a superseded
                // revision is not there any more (see ViewAttachment).
                DocumentMaintenance document = documentMaintenanceRepo
                    .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentTransactionId }, null, db, 1, 1)
                    .FirstOrDefault();
                if (document == null)
                    return Content(PreviewMessagePage(title, "Dokumen tidak ditemukan atau sudah obsolete. Revisi lama dapat dilihat lewat History."), "text/html; charset=utf-8");
                if (document.STATUS != "1" && document.STATUS != "5")
                    return Content(PreviewMessagePage(title, "Hanya dokumen berstatus Approved atau Published yang dapat diunduh sebagai PDF."), "text/html; charset=utf-8");
                if (purpose == Services.DocumentExportService.Master && document.STATUS != "5"
                    && !Services.DocumentAccessService.IsReceivedByQms(db, document.DOCUMENT_TRANSACTION_ID))
                    return Content(PreviewMessagePage(title, "Salinan MASTER baru tersedia setelah registrasi dokumen diterima QMS."), "text/html; charset=utf-8");

                string webRootPath = Environment.WebRootPath;
                string fullPath = Services.UploadPath.Resolve(webRootPath, document.FILE_PATH);
                if (!System.IO.File.Exists(fullPath))
                    return Content(PreviewMessagePage(title, "File dokumen tidak ditemukan."), "text/html; charset=utf-8");

                byte[] bytes;
                string suffix;
                if (purpose == Services.DocumentExportService.Uncontrolled)
                {
                    DBResult built = BuildUncontrolledPdf(webRootPath, fullPath, document, out bytes, withMaster: true);
                    if (!built.status)
                        return Content(PreviewMessagePage(title, built.message), "text/html; charset=utf-8");
                    Services.DocumentExportService.Record(db, documentTransactionId, document.DOCUMENT_CODE, document.REVISION,
                        purpose, recipient, notes, username);
                    suffix = "UNCONTROLLED COPY";
                }
                else
                {
                    DBResult ensured = EnsureApprovalPdf(webRootPath, fullPath, document, out string basePdf);
                    if (!ensured.status)
                        return Content(PreviewMessagePage(title, ensured.message), "text/html; charset=utf-8");

                    // Numbered only once the approval PDF exists, so a failed render never uses up a number.
                    int? copyNo = Services.DocumentExportService.Record(db, documentTransactionId, document.DOCUMENT_CODE, document.REVISION,
                        purpose, recipient, notes, username);

                    string tempPdf = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DCS_" + Guid.NewGuid().ToString("N") + ".pdf");
                    try
                    {
                        System.IO.File.Copy(basePdf, tempPdf);
                        if (purpose == Services.DocumentExportService.Master)
                        {
                            // A migrated scan already carries the paper MASTER stamp (2026-11-13).
                            if (!Services.DocumentAccessService.IsMigrated(db, document.DOCUMENT_TRANSACTION_ID))
                                AddImageStamps(tempPdf, tempPdf, webRootPath + StampMasterImage, null, layout: StampLayoutFor(document));
                            suffix = "MASTER";
                        }
                        else
                        {
                            // A controlled copy is a copy of the master: it shows MASTER too (Hendra 2026-11-25).
                            if (HasMasterCopy(document))
                                AddImageStamps(tempPdf, tempPdf, webRootPath + StampMasterImage, null, layout: StampLayoutFor(document));
                            string note = "Copy No. " + copyNo + " · To: " + recipient
                                + " · Issued by " + username + " on " + DateTime.Now.ToString("dd MMM yyyy HH:mm");
                            StampNumberedControlledCopy(tempPdf, webRootPath + StampControlledCopyImage, note, StampLayoutFor(document));
                            suffix = "CONTROLLED COPY " + copyNo?.ToString("00");
                        }
                        // the copy number goes into the QR, so a scan tells whether this copy is still in circulation
                        AddDocumentQr(tempPdf, StampLayoutFor(document), document.DOCUMENT_CODE, document.REVISION,
                            purpose == Services.DocumentExportService.Controlled ? copyNo : null);
                        bytes = System.IO.File.ReadAllBytes(tempPdf);
                    }
                    finally
                    {
                        if (System.IO.File.Exists(tempPdf)) System.IO.File.Delete(tempPdf);
                    }
                }

                Services.DocumentAccessLogService.Log(db, HttpContext, Services.DocumentAccessLogService.Download,
                    document.DOCUMENT_TRANSACTION_ID, document.FILE_PATH);

                // e.g. "HMMI_PDM_2026_003 Rev.00 - CONTROLLED COPY 03.pdf"
                string safeCode = string.Join("_", (document.DOCUMENT_CODE ?? "Document").Split(System.IO.Path.GetInvalidFileNameChars()));
                string fileName = safeCode + " Rev." + (document.REVISION ?? 0).ToString("00") + " - " + suffix + ".pdf";
                var disposition = new System.Net.Mime.ContentDisposition { Inline = true, FileName = fileName };
                Response.Headers["Content-Disposition"] = disposition.ToString();
                return File(bytes, "application/pdf");
            }
            catch (Exception ex)
            {
                return Content(PreviewMessagePage(title, ex.Message), "text/html; charset=utf-8");
            }
        }

        // The master copy exists once QMS has received the registration or the document is Published
        // (same rule as ResolveStamps). A migrated scan carries the paper MASTER stamp already.
        private bool HasMasterCopy(DocumentMaintenance document) =>
            !Services.DocumentAccessService.IsMigrated(db, document.DOCUMENT_TRANSACTION_ID)
            && (document.STATUS == "5" || Services.DocumentAccessService.IsReceivedByQms(db, document.DOCUMENT_TRANSACTION_ID));

        // CONTROLLED COPY stamp on every page where the Stamp Layout puts it, with the copy
        // number, recipient and issuer under it (same drawing as BuildControlledCopies).
        private static void StampNumberedControlledCopy(string pdfPath, string stampImagePath, string note, Services.StampLayoutService.Layout layout)
        {
            if (PdfSharp.Fonts.GlobalFontSettings.FontResolver is not CustomFontResolver)
                PdfSharp.Fonts.GlobalFontSettings.FontResolver = new CustomFontResolver();

            using (PdfDocument document = PdfReader.Open(pdfPath, PdfDocumentOpenMode.Modify))
            using (XImage stamp = XImage.FromFile(stampImagePath))
            {
                document.Version = 17;
                int pageNo = 0;
                foreach (PdfPage page in document.Pages)
                {
                    using XGraphics gfx = XGraphics.FromPdfPage(page);
                    DrawControlledCopyStamp(gfx, page, ++pageNo, stamp, note, layout);
                }
                document.Save(pdfPath);
            }
        }

        private static void DrawControlledCopyStamp(XGraphics gfx, PdfPage page, int pageNo, XImage stamp, string note, Services.StampLayoutService.Layout layout)
        {
            double pageWidth = page.Width.Point, pageHeight = page.Height.Point;
            layout.Draw(gfx, Services.StampLayoutService.Controlled, pageWidth, pageHeight, stamp, pageNo,
                new[] { note }, new XFont("Arial", 7, XFontStyleEx.Bold), StampNoteBrush());
        }

        // COPY_QTY copies of the approval PDF in one file. Each copy is imported from a fresh
        // reader so the stamps of one copy never land on the pages of another.
        private static byte[] BuildControlledCopies(string basePdf, string stampImagePath, int copies, string note, Services.StampLayoutService.Layout layout, out int pageCount,
            string qrUrl = null)
        {
            if (PdfSharp.Fonts.GlobalFontSettings.FontResolver is not CustomFontResolver)
                PdfSharp.Fonts.GlobalFontSettings.FontResolver = new CustomFontResolver();

            pageCount = 0;
            using PdfDocument output = new PdfDocument();
            output.Version = 17;
            using XImage stamp = XImage.FromFile(stampImagePath);
            using XImage qr = qrUrl == null ? null : Services.DocumentQrService.Image(qrUrl);

            for (int copy = 1; copy <= copies; copy++)
            {
                using PdfDocument source = PdfReader.Open(basePdf, PdfDocumentOpenMode.Import);
                pageCount = source.PageCount;
                int pageNo = 0;
                foreach (PdfPage sourcePage in source.Pages)
                {
                    PdfPage page = output.AddPage(sourcePage);
                    using XGraphics gfx = XGraphics.FromPdfPage(page);
                    DrawControlledCopyStamp(gfx, page, ++pageNo, stamp, "Copy " + copy + " of " + copies + " · " + note, layout);
                    if (qr != null) Services.DocumentQrService.Draw(gfx, layout, page, pageNo, qr);
                }
            }

            using var stream = new MemoryStream();
            output.Save(stream, false);
            return stream.ToArray();
        }

        // The approval PDF of a document file: the file itself when it is a PDF, otherwise the
        // cached TEMP_<name>.pdf, generated (fields and signatures) when missing. Shared cache:
        // callers stamp a copy, never this file.
        private DBResult EnsureApprovalPdf(string webRootPath, string sourceFullPath, DocumentMaintenance documentMaintenance, out string basePdf)
        {
            string fileName = System.IO.Path.GetFileName(sourceFullPath);
            if (GetFileExtension(fileName).Equals("pdf", StringComparison.OrdinalIgnoreCase))
            {
                basePdf = sourceFullPath;
                return new DBResult(true, "OK");
            }

            basePdf = ApprovalPdfCachePath(sourceFullPath);
            // built once under a lock, never seen half written (PreviewFileService, 2026-11-21)
            return Services.PreviewFileService.EnsureCache(basePdf,
                building => GeneratePengesahanPdf(webRootPath, documentMaintenance.FILE_PATH, documentMaintenance, building));
        }

        private static string ApprovalPdfCachePath(string sourceFullPath) =>
            DMS.Services.UploadPath.Root + Services.PreviewFileService.TempFolder + "TEMP_"
            + System.IO.Path.GetFileNameWithoutExtension(sourceFullPath) + ".pdf";

        // The approval PDF (see EnsureApprovalPdf) copied to a work file of this request's own, to
        // stamp and hand to the browser (view / print, concurrency fix 2026-11-21).
        private DBResult CopyApprovalPdf(string webRootPath, string sourceFullPath, DocumentMaintenance documentMaintenance,
            string kind, out string workRelative)
        {
            string baseName = System.IO.Path.GetFileNameWithoutExtension(sourceFullPath);
            if (GetFileExtension(System.IO.Path.GetFileName(sourceFullPath)).Equals("pdf", StringComparison.OrdinalIgnoreCase))
                return Services.PreviewFileService.CopyToWorkFile(sourceFullPath, baseName, kind, null, out workRelative);

            return Services.PreviewFileService.CopyToWorkFile(ApprovalPdfCachePath(sourceFullPath), baseName, kind,
                building => GeneratePengesahanPdf(webRootPath, documentMaintenance.FILE_PATH, documentMaintenance, building),
                out workRelative);
        }

        // The Excel previews hand the whole source file to the browser, so they follow the
        // source rule of DownloadAttachment (creator and Document Control only, 2026-11-10).
        private IActionResult SourceFileDenied(string filePath)
        {
            string path = "/" + (filePath ?? "").Replace("\\", "/").TrimStart('/');
            if (!path.StartsWith("/Upload/ATTACHMENT/DOCUMENT_TRANSACTION/", StringComparison.OrdinalIgnoreCase)) return null;
            if (Services.DocumentAccessService.CanDownloadSource(db, GetLoginUsername(), Services.DocumentAccessService.FindDocumentByFile(db, path))) return null;
            return Content(PreviewMessagePage("Preview Excel tidak tersedia",
                "Preview Excel hanya untuk pembuat dokumen dan Document Control. Gunakan Preview PDF."), "text/html; charset=utf-8");
        }

        // Red bordered box, centred at the bottom like the CONTROLLED COPY stamp. Each line of
        // the note ('\n') gets its own row; DrawString does not wrap.
        private static void DrawUncontrolledStamp(XGraphics gfx, PdfPage page, double margin, string note)
        {
            string[] lines = note.Split('\n');
            // About as tall as the CONTROLLED COPY image (130 pt wide), so it stays below the page frame.
            const double width = 290, lineHeight = 8;
            double height = 22 + lines.Length * lineHeight + 3;
            double x = (page.Width - width) / 2;
            double y = page.Height - height - margin;
            XColor red = XColor.FromArgb(200, 198, 40, 40);
            var brush = new XSolidBrush(red);
            var noteFont = new XFont("Arial", 6.5, XFontStyleEx.Regular);

            gfx.DrawRectangle(new XPen(red, 1.6), x, y, width, height);
            gfx.DrawString("UNCONTROLLED COPY", new XFont("Arial", 14, XFontStyleEx.Bold), brush,
                new XRect(x, y + 3, width, 18), XStringFormats.Center);
            for (int i = 0; i < lines.Length; i++)
            {
                gfx.DrawString(lines[i], noteFont, brush,
                    new XRect(x + 4, y + 21 + i * lineHeight, width - 8, lineHeight), XStringFormats.Center);
            }
        }

        /// <summary>
        /// Which stamps a document PDF gets (ISO 9001 7.5.3, decided by Hendra 2026-11-10).
        /// <list type="bullet">
        /// <item>OBSOLETE: superseded revision; replaces the others.</item>
        /// <item>MASTER: once QMS has received the registration (Accepted, Sent or Partially Sent)
        /// or the document is Published, until it becomes obsolete. Before, only Accepted counted,
        /// so the stamp disappeared as soon as QMS sent the distribution. Only in the QMS menus
        /// (type 2: Document Control Dashboard, Document Registration) and only for Document
        /// Control users: the master belongs to QMS (Hendra 2026-11-10). The type comes from the
        /// browser, hence the user check.</item>
        /// <item>CONTROLLED COPY: end user view only (type 3) and only for a department the
        /// document was sent to, from the moment it is sent. Acknowledge is the receipt record and
        /// no longer holds the stamp back (before: only after every department acknowledged).</item>
        /// </list>
        /// </summary>
        /// <summary>
        /// The P4D registration of this revision was rejected by QMS and it was never accepted or
        /// sent (2026-12-10). Registrations retired with the revision count too; a revision that
        /// never had a registration (older or migrated documents) is not "rejected".
        /// </summary>
        private bool RejectedByQms(int? transactionId)
        {
            if (transactionId == null) return false;
            object value = Services.OrgChangeService.Scalar(db, @"
                SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_R_CTRL_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @t AND ISNULL(OPERATION_TYPE, 1) = 1 AND STATUS = '3')
                             AND NOT EXISTS (SELECT 1 FROM dbo.TB_R_CTRL_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @t AND ISNULL(OPERATION_TYPE, 1) = 1 AND STATUS IN ('2', '5', '6'))
                            THEN 1 ELSE 0 END", ("@t", transactionId.Value));
            return Convert.ToInt32(value) == 1;
        }

        private (string master, string controlledCopy, string obsolete) ResolveStamps(
            string webRootPath, DocumentMaintenance currentDocument, bool isObsolete, string viewerType, int? obsoleteTransactionId = null)
        {
            // A revision QMS rejected in P4D and never accepted was never the master nor in force:
            // no stamp at all, also once it is in the history (Hendra 2026-12-10).
            if (RejectedByQms(isObsolete ? obsoleteTransactionId : currentDocument?.DOCUMENT_TRANSACTION_ID))
                return (null, null, null);

            // An obsolete revision was the master copy: it keeps MASTER next to OBSOLETE (Hendra
            // 2026-11-25). A migrated scan already carries the paper MASTER stamp.
            if (isObsolete)
                return (Services.DocumentAccessService.IsMigrated(db, obsoleteTransactionId) ? null : webRootPath + StampMasterImage,
                        null, webRootPath + StampObsoleteImage);

            int? id = currentDocument.DOCUMENT_TRANSACTION_ID;
            bool isPublished = currentDocument.STATUS == "5";
            // A migrated scan already carries the paper MASTER stamp: no second one (2026-11-13).
            bool isMaster = viewerType == "2"
                && !Services.DocumentAccessService.IsMigrated(db, id)
                && (isPublished || Services.DocumentAccessService.IsReceivedByQms(db, id))
                && Services.DocumentAccessService.IsDocumentControlFor(db, GetLoginUsername(), id);
            bool isControlledCopy = viewerType == "3"
                && (isPublished || currentDocument.STATUS == "1")
                && Services.DocumentAccessService.IsDistributedToUser(db, GetLoginUsername(), id);
            // Reference Access (2026-11-18): read for learning, not a held copy - UNCONTROLLED
            // COPY in the bottom slot, whatever view type the browser asked for.
            bool isReference = !isMaster && !isControlledCopy
                && Services.DocumentAccessService.IsReferenceOnly(db, GetLoginUsername(), id);

            return (isMaster ? webRootPath + StampMasterImage : null,
                    isControlledCopy ? webRootPath + StampControlledCopyImage
                        : isReference ? webRootPath + StampUncontrolledCopyImage : null,
                    null);
        }

        private void DxSetCellValueBlackFont(DevExpress.Spreadsheet.Cell cell, string value)
            => Services.TemplateMarkerService.SetValueBlackFont(cell, value);

        // Kalau target cell ternyata bagian NON-ANCHOR dari merged region (mis.
        // header "Nomor Dokumen"/"Revisi" di template SPR yang value-cell-nya
        // di-merge lebar ke kanan), nulis langsung ke situ gagal/nggak kebaca
        // (persis kasus yang sudah didokumentasikan di DxWriteNameCellSafely) -
        // dialihkan ke anchor (kiri-atas) merge itu dulu. Beda dari
        // DxWriteNameCellSafely, helper ini TIDAK membuat merge baru kalau belum
        // ada, cuma redirect kalau memang sudah ke-merge dari template aslinya
        // (dipakai untuk field header sederhana TYPE 1/3, bukan kotak nama/tanda
        // tangan approver). Ditemukan 2026-08-27 - header Nomor Dokumen/Tanggal
        // Dikeluarkan/Revisi/Tanggal Revisi SIPOCOR kosong total di hasil cetak.
        private DevExpress.Spreadsheet.Cell DxResolveMergeAnchor(DevExpress.Spreadsheet.Cell cell)
            => Services.TemplateMarkerService.ResolveMergeAnchor(cell);

        // Baris nama & posisi pengesahan sering menimpa teks contoh lama di
        // template (lihat komentar DxWriteNameCellSafely) yang formatnya beda-beda
        // antar file template (warna, bold, rata kiri/kanan) - dipaksa konsisten
        // (center, non-bold) supaya tidak ikut kebawa dari template asli.
        private void DxSetCellValueBlackFontBottomAligned(DevExpress.Spreadsheet.Cell cell, string value)
            => Services.TemplateMarkerService.SetValueBlackFontBottomAligned(cell, value);

        // Rata kiri-tengah (request Hendra 2026-08-26) - dipakai tabel "LEMBAR
        // MENGETAHUI" (WriteLembarMengetahuiSection) yang defaultnya center-align
        // dari template, bikin teks pendek (kode divisi/nama) terasa "mengambang"
        // di tengah kolom lebar.
        private void DxSetCellValueBlackFontLeftMiddleAligned(DevExpress.Spreadsheet.Cell cell, string value)
        {
            DxSetCellValueBlackFont(cell, value);
            cell.Alignment.Horizontal = DevExpress.Spreadsheet.SpreadsheetHorizontalAlignment.Left;
            cell.Alignment.Vertical = DevExpress.Spreadsheet.SpreadsheetVerticalAlignment.Center;
        }

        /// <summary>
        /// Tulis nama ke cell - kalau cell itu ternyata bagian dari merged region
        /// (mis. template SOP yang menggabungkan area gambar tanda tangan + baris
        /// nama jadi satu kotak), value dialihkan ke cell anchor (kiri-atas) merge
        /// itu supaya benar-benar tampil, bukan ke cell non-anchor yang tidak
        /// dirender. Kalau belum ada merge, buat baru selebar mergeCellCol.
        /// </summary>
        private void DxWriteNameCellSafely(DevExpress.Spreadsheet.Worksheet sheet, int row, int col, int mergeCellCol, string value)
            => Services.TemplateMarkerService.WriteNameCellSafely(sheet, row, col, mergeCellCol, value);

        // Kotak tanda tangan "Disetujui/Diperiksa/Dibuat" - khusus SPR (SIPOCOR),
        // sheet Cover saja (request Hendra 2026-08-21). TB_M_EXCEL_TEMPLATE TIDAK
        // punya baris DIGITAL_SIGN sama sekali untuk DOCUMENT_ID=15 (dicek
        // langsung - kosong), dan mekanisme generik di atas (type2Templates)
        // cuma bisa mewakili 3 kotak (satu approver per kotak) - template SPR ini
        // justru punya 4 KOTAK TANDA TANGAN TERPISAH meski "Dibuat" cuma SATU
        // judul yang membentang di atas 2 di antaranya (Dept. Head & Staff/Section
        // Head sama-sama "Dibuat", bukan approver tunggal). Makanya dibuat method
        // khusus di sini, sama seperti WriteRelatedDivisionSection di bawah -
        // bukan diperluas ke mekanisme generik (risiko regresi ke 8 tipe dokumen
        // lain yang sudah pakai itu).
        //
        // Koordinat sel awalnya ditemukan dengan membuka langsung file yang
        // di-upload user (tes-134317479101019728.xlsx, DOCUMENT_TRANSACTION_ID=4) -
        // baris 37-39 (0-indexed 36-38) = area gambar tanda tangan, kolom N/P/R/T
        //
        // Diturunkan ke row 36-38 (0-indexed 35-37) - 2026-08-27, user geser satu
        // baris di template (SPR.xlsx) sehingga baris kosong area tanda tangan
        // sekarang PERSIS di bawah header "Disetujui/Diperiksa/Dibuat" (row 36),
        // bukan lagi row 37 - koordinat lama nyerempet 1 baris ke bawah, tumpang
        // tindih baris caption "EO/Div. Head/Dept. Head/Staff-Section Head" (row 39),
        // gambar jadi kelihatan naik/kurang rapi dalam kotaknya. Kalau template
        // digeser lagi, ukur ulang jarak baris kosong antara header dan caption ini,
        // jangan asumsikan sama - lihat juga catatan serupa di
        // WriteRelatedDivisionSection.tableEndRow.
        // (0-indexed 13/15/17/19) = Disetujui(EO)/Diperiksa(Div.Head)/
        // Dibuat-kiri(Dept.Head)/Dibuat-kanan(Staff/Section Head, diisi PEMBUAT
        // DOKUMEN, bukan dari TB_R_APPROVAL_D). Label jabatan (EO/Div. Head/
        // Dept. Head/Staff/Section Head) di baris 40 sudah teks statis di
        // template, TIDAK perlu ditulis ulang - method ini cuma menempelkan
        // gambar tanda tangan. Dicocokkan lewat POSITION_ID approver (5=EO,
        // 4=Div.Head, 3=Dept.Head - lihat sp_UserPosition_InsertUpdate.sql),
        // BUKAN urutan WORKFLOW_SEQ tetap, supaya tetap benar walau urutan
        // approval berbeda-beda per Document Level. Kalau template SPR diganti
        // lagi, petakan ulang koordinat ini dari nol, jangan asumsikan sama.
        private void WriteSprSignatureSection(DevExpress.Spreadsheet.Worksheet sheet, IList<ApprovalDetail> approvalDetails, User creator, string webRootPath, int? documentTransactionId)
        {
            const int signRowStart = 35; // Excel row 36 (0-indexed) - atas area gambar tanda tangan
            const int signRowSpan = 3;   // baris 36-38 (baris 39 = caption EO/Div.Head/dst, jangan ikut)
            const int signColSpan = 2;   // tiap kotak selebar 2 kolom (mis. N:O)
            const int disetujuiCol = 13; // Excel col N - EO
            const int diperiksaCol = 15; // Excel col P - Div. Head
            const int dibuatDeptCol = 17; // Excel col R - Dept. Head (bagian kiri "Dibuat")
            const int dibuatStaffCol = 19; // Excel col T - Staff/Section Head/pembuat (bagian kanan "Dibuat")

            // fullSignPath = PNG tanda tangan elektronik (2026-11-06), null = belum ditandatangani
            void PlaceSignature(int col, string fullSignPath)
            {
                if (string.IsNullOrEmpty(fullSignPath)) return;
                if (System.IO.File.Exists(fullSignPath))
                {
                    DxAddPicture(sheet, fullSignPath, signRowStart, col, signColSpan, signRowSpan);
                }
            }

            ApprovalDetail FindApprovedByPosition(int positionId) => approvalDetails.FirstOrDefault(x =>
            {
                if (!"1".Equals(x.STATUS)) return false; // tanda tangan cuma tampil kalau sudah Approved
                User approverUser = UserRepo.Instance.GetByKey(new User { USERNAME = x.APPROVER }, db);
                return approverUser != null && approverUser.POSITION_ID == positionId;
            });

            ApprovalDetail eoApproval = FindApprovedByPosition(5);
            if (eoApproval != null)
            {
                PlaceSignature(disetujuiCol, SignatureImage(documentTransactionId, Services.SignatureService.KindApproval, eoApproval.APPROVAL_DETAIL_ID?.ToString()));
            }

            ApprovalDetail divHeadApproval = FindApprovedByPosition(4);
            if (divHeadApproval != null)
            {
                PlaceSignature(diperiksaCol, SignatureImage(documentTransactionId, Services.SignatureService.KindApproval, divHeadApproval.APPROVAL_DETAIL_ID?.ToString()));
            }

            ApprovalDetail deptHeadApproval = FindApprovedByPosition(3);
            if (deptHeadApproval != null)
            {
                PlaceSignature(dibuatDeptCol, SignatureImage(documentTransactionId, Services.SignatureService.KindApproval, deptHeadApproval.APPROVAL_DETAIL_ID?.ToString()));
            }

            // Pembuat dokumen SELALU tanda tangan tanpa syarat status approval -
            // box "Staff/Section Head" ini bukan approver TB_R_APPROVAL_D sama
            // sekali (sama seperti WriteCreatorIntoBox() di mekanisme generik di
            // atas).
            if (creator != null) PlaceSignature(dibuatStaffCol, SignatureImage(documentTransactionId, Services.SignatureService.KindCreator, ""));
        }

        // Fitur "Divisi Terkait" - khusus SPR (SIPOCOR) Level 2 (request Hendra
        // 2026-08-20). Menulis baris marker (satu kolom per divisi - kolomnya
        // dibaca langsung dari header row H13 di file, TIDAK di-hardcode, supaya
        // otomatis ikut kalau template diedit lagi) dan tabel "Mengetahui Divisi
        // Terkait" (baris dinamis, satu per divisi terkait yang dipilih creator)
        // di sheet Cover. Koordinat baris/kolom tabel & header MASIH hardcode ke
        // layout SPR2.xlsx saat ini (row 13/14 = header/marker, row 18-29 =
        // tabel Mengetahui, kolom H/J/L) - kalau template diganti lagi, petakan
        // ulang koordinat ini dari nol, jangan asumsikan sama.
        //
        // tableEndRow diturunkan dari 32 ke 27 (2026-08-27, dicek ulang setelah
        // user geser satu baris di template) - baris "Remarks:" sekarang mulai
        // di row 29 (0-indexed), jadi slot terakhir yang aman buat entry 2-baris
        // adalah start di row 27 (berakhir row 28, masih sebelum Remarks). Kapasitas
        // tabel jadi ~6 divisi (dari sebelumnya ~8) - lebih dari cukup untuk kasus
        // nyata, tapi kalau template digeser lagi, ukur ulang jarak ke "Remarks:".
        private void WriteRelatedDivisionSection(DevExpress.Spreadsheet.Worksheet sheet, DocumentMaintenance documentMaintenance, string webRootPath)
        {
            const int headerRow = 12;      // Excel row 13 (0-indexed)
            const int markerRow = 13;      // Excel row 14
            const int firstDivisionCol = 1; // Excel col B
            const int tableStartRow = 17;  // Excel row 18
            const int tableEndRow = 27;    // Excel row 28 (baris awal terakhir yang aman - berakhir row 29, masih sebelum "Remarks:")
            const int divisiCol = 7;       // Excel col H
            const int kepalaDivisiCol = 9; // Excel col J
            const int tandaTanganCol = 11; // Excel col L

            // DIVISION_ROLE per divisi (request Hendra 2026-08-20) - Main PIC
            // sekarang dipilih manual & disimpan di tabel ini sendiri (boleh lebih
            // dari satu divisi), TIDAK LAGI otomatis diturunkan dari
            // TB_R_DOCUMENT.DIVISION. ACKNOWLEDGED_FLAG dibaca dari kolom yang
            // sama seperti sebelumnya (acknowledgment sudah lepas dari
            // TB_R_APPROVAL_D, lihat DocumentMaintenance_RelatedDivision_Role_Migration.sql).
            Dictionary<string, string> roleByDivision = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, bool> acknowledgedByDivision = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = db.Database.GetDbConnection().CreateCommand())
            {
                if (cmd.Connection.State != System.Data.ConnectionState.Open) cmd.Connection.Open();
                cmd.CommandText = "SELECT DIVISION_CODE, DIVISION_ROLE, ACKNOWLEDGED_FLAG FROM TB_R_DOCUMENT_RELATED_DIVISION WHERE DOCUMENT_TRANSACTION_ID = @id";
                var idParam = cmd.CreateParameter();
                idParam.ParameterName = "@id";
                idParam.Value = documentMaintenance.DOCUMENT_TRANSACTION_ID;
                cmd.Parameters.Add(idParam);
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        string divisionCode = reader.GetString(0);
                        roleByDivision[divisionCode] = reader.GetString(1);
                        acknowledgedByDivision[divisionCode] = reader.GetBoolean(2);
                    }
                }
            }

            // Baris marker (◎ Main PIC / ○ Related / - none) - kolom dibaca
            // langsung dari header row, berhenti di kolom kosong pertama.
            // Peran "Note Related" (●) sempat ada lalu dihapus lagi (request
            // Hendra 2026-08-20 revisi ke-3) - kalau DIVISION_ROLE lama masih
            // menyimpan nilai itu (data historis), tetap jatuh ke cabang
            // "○" di bawah, bukan error.
            for (int col = firstDivisionCol; ; col++)
            {
                string divisionCode = sheet[headerRow, col].Value.ToString().Trim();
                if (string.IsNullOrEmpty(divisionCode)) break;

                string marker = "-";
                if (roleByDivision.TryGetValue(divisionCode, out string role))
                {
                    marker = role.Equals("MAIN_PIC", StringComparison.OrdinalIgnoreCase) ? "◎" : "○"; // RELATED
                }

                DxSetCellValueBlackFont(sheet[markerRow, col], marker);
            }

            // Tabel "Mengetahui Divisi Terkait" - satu baris per divisi yang punya
            // role apapun (Main PIC MAUPUN Related) ikut tanda tangan Mengetahui.
            // Sebelumnya cuma role RELATED yang dimasukkan (Main PIC dianggap
            // cukup terwakili di baris marker ◎) - diubah atas request user
            // 2026-08-27: kolom tanda tangan tetap harus terisi untuk Main PIC
            // juga, bukan cuma Related.
            List<string> relatedDivisions = roleByDivision.Keys.ToList();

            // Gambar tanda tangan di-spanning 2 baris template (bukan 1) supaya cukup
            // tinggi buat kebaca (request Hendra 2026-08-21) - baris tunggal (~20pt,
            // dirancang buat teks biasa) bikin gambar kegepeng nyaris tak kebaca,
            // dibanding kotak Disetujui/Diperiksa/Dibuat yang tingginya ~75pt lewat 3
            // baris. SENGAJA pakai cara spanning-baris (bukan sheet.Rows[i].Height=X) -
            // sudah dicoba menaikkan Height satu baris secara eksplisit (bahkan sampai
            // nilai ekstrem 100pt) dan TIDAK berpengaruh sama sekali ke hasil render
            // PDF (diuji 2026-08-21) - entah kenapa DevExpress mengabaikannya di jalur
            // export ini. Konsekuensi: kapasitas tabel berkurang jadi separuh (~8
            // divisi terkait, dari sebelumnya ~16) - lebih dari cukup untuk kasus nyata.
            const int signRowSpan = 2;

            int tableRow = tableStartRow;
            foreach (string divisionCode in relatedDivisions)
            {
                if (tableRow > tableEndRow) break; // jangan overflow ke area di luar tabel

                string headUsername = null, headFullName = null, headSignaturePath = null;
                using (var cmd = db.Database.GetDbConnection().CreateCommand())
                {
                    if (cmd.Connection.State != System.Data.ConnectionState.Open) cmd.Connection.Open();
                    cmd.CommandText = "SELECT TOP 1 U.USERNAME, COALESCE(NULLIF(LTRIM(RTRIM(U.DOCUMENT_NAME)), ''), U.FULL_NAME), U.SIGNATURE_PATH " +
                        "FROM TB_M_USER_POS UP JOIN TB_M_USER U ON UP.USERNAME = U.USERNAME " +
                        "WHERE UP.POSITION_ID = 4 AND UP.DIVISION = @div";
                    var divParam = cmd.CreateParameter();
                    divParam.ParameterName = "@div";
                    divParam.Value = divisionCode;
                    cmd.Parameters.Add(divParam);
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            headUsername = reader.GetString(0);
                            headFullName = reader.IsDBNull(1) ? null : reader.GetString(1);
                            headSignaturePath = reader.IsDBNull(2) ? null : reader.GetString(2);
                        }
                    }
                }

                DxSetCellValueBlackFont(sheet[tableRow, divisiCol], divisionCode);

                if (headUsername != null)
                {
                    DxSetCellValueBlackFont(sheet[tableRow, kepalaDivisiCol], headFullName);

                    bool acknowledged = acknowledgedByDivision.TryGetValue(divisionCode, out bool ackFlag) && ackFlag;

                    // Tanda tangan elektronik "Mengetahui" (2026-11-06), menggantikan gambar SIGNATURE_PATH
                    string signPath = acknowledged
                        ? SignatureImage(documentMaintenance.DOCUMENT_TRANSACTION_ID, Services.SignatureService.KindAcknowledge, divisionCode)
                        : null;
                    if (signPath != null)
                    {
                        if (System.IO.File.Exists(signPath))
                        {
                            DxAddPicture(sheet, signPath, tableRow, tandaTanganCol, 2, signRowSpan);
                        }
                    }
                }
                else
                {
                    DxSetCellValueBlackFont(sheet[tableRow, kepalaDivisiCol], "(Div. Head not assigned)");
                }

                tableRow += signRowSpan;
            }
        }

        // Fitur "Divisi Terkait" - sheet "LEMBAR MENGETAHUI" pada template PDM
        // (Pedoman, DOCUMENT_ID=1) & PRO (Prosedur, DOCUMENT_ID=2), Level 2
        // (request Hendra 2026-08-26 - kotak tanda tangan divisi yang mengetahui
        // belum pernah terisi otomatis dari aplikasi). Beda dari
        // WriteRelatedDivisionSection (SPR) di atas: sheet ini TIDAK punya baris
        // marker Main PIC/Related terpisah, cuma satu tabel lurus
        // "No. | Divisi | Nama | Tanda Tangan" (dicek langsung dari file
        // tes_dokumen_prosedur_1-134321880018518093.xlsx, DOCUMENT_TRANSACTION_ID=7),
        // jadi SEMUA divisi terkait ditulis di sini apapun DIVISION_ROLE-nya
        // (beda dari SPR yang cuma menulis role RELATED ke tabelnya karena Main
        // PIC sudah terwakili di baris marker terpisah).
        //
        // Koordinat baris/kolom (0-indexed) ditemukan dari file yang sama:
        // header "No./Divisi/Nama/Tanda Tangan" di row 16 (statis, tidak perlu
        // ditulis ulang), tabel mulai row 18, tiap baris data di-merge 2 baris
        // (mis. D18:E19, F18:O19, P18:Z19, AA18:AL19) sampai baris aman terakhir
        // row 54 - kalau template diganti lagi, petakan ulang koordinat ini dari
        // nol, jangan asumsikan sama.
        private void WriteLembarMengetahuiSection(DevExpress.Spreadsheet.Worksheet sheet, DocumentMaintenance documentMaintenance, string webRootPath)
        {
            const int noCol = 3;           // Excel col D
            const int divisiCol = 5;       // Excel col F (merge F:O)
            const int namaCol = 15;        // Excel col P (merge P:Z)
            const int tandaTanganCol = 26; // Excel col AA (merge AA:AL)
            const int tableStartRow = 17;  // Excel row 18
            const int tableEndRow = 53;    // Excel row 54 (baris terakhir yang aman di template)
            const int rowSpan = 2;         // tiap baris tabel di-merge 2 baris

            // Kolom "Divisi" cukup kode saja (mis. "CED", bukan "CED - Corporate &
            // External Affairs Div") supaya tidak kepanjangan/terpotong di kolom
            // tabel yang sempit (request Hendra 2026-08-26, dicek langsung dari
            // hasil cetak - nama lengkap ke-truncate).
            var relatedDivisions = new List<(string Code, bool Acknowledged, string HeadFullName, string HeadSignaturePath)>();
            using (var cmd = db.Database.GetDbConnection().CreateCommand())
            {
                if (cmd.Connection.State != System.Data.ConnectionState.Open) cmd.Connection.Open();
                // Kepala Divisi dicari lewat POSITION_ID=4 (Div. Head), pola sama
                // persis seperti WriteRelatedDivisionSection di atas.
                cmd.CommandText = "SELECT RD.DIVISION_CODE, RD.ACKNOWLEDGED_FLAG, COALESCE(NULLIF(LTRIM(RTRIM(U.DOCUMENT_NAME)), ''), U.FULL_NAME), U.SIGNATURE_PATH " +
                    "FROM TB_R_DOCUMENT_RELATED_DIVISION RD " +
                    "OUTER APPLY (SELECT TOP 1 UP.USERNAME FROM TB_M_USER_POS UP WHERE UP.POSITION_ID = 4 AND UP.DIVISION = RD.DIVISION_CODE) DH " +
                    "LEFT JOIN TB_M_USER U ON U.USERNAME = DH.USERNAME " +
                    "WHERE RD.DOCUMENT_TRANSACTION_ID = @id ORDER BY RD.DIVISION_CODE";
                var idParam = cmd.CreateParameter();
                idParam.ParameterName = "@id";
                idParam.Value = documentMaintenance.DOCUMENT_TRANSACTION_ID;
                cmd.Parameters.Add(idParam);
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        relatedDivisions.Add((
                            reader.GetString(0),
                            !reader.IsDBNull(1) && reader.GetBoolean(1),
                            reader.IsDBNull(2) ? null : reader.GetString(2),
                            reader.IsDBNull(3) ? null : reader.GetString(3)));
                    }
                }
            }

            int tableRow = tableStartRow;
            int no = 1;
            foreach (var division in relatedDivisions)
            {
                if (tableRow > tableEndRow) break; // jangan overflow ke area di luar tabel

                DxSetCellValueBlackFontLeftMiddleAligned(sheet[tableRow, noCol], (no++).ToString());
                DxSetCellValueBlackFontLeftMiddleAligned(sheet[tableRow, divisiCol], division.Code);

                if (division.HeadFullName != null)
                {
                    DxSetCellValueBlackFontLeftMiddleAligned(sheet[tableRow, namaCol], division.HeadFullName);

                    // Tanda tangan elektronik "Mengetahui" (2026-11-06), menggantikan gambar SIGNATURE_PATH
                    string signPath = division.Acknowledged
                        ? SignatureImage(documentMaintenance.DOCUMENT_TRANSACTION_ID, Services.SignatureService.KindAcknowledge, division.Code)
                        : null;
                    if (signPath != null)
                    {
                        if (System.IO.File.Exists(signPath))
                        {
                            // Kolom Tanda Tangan sudah di-merge di template (mis.
                            // AA18:AL19) - pakai merge yang sudah ada sebagai target
                            // gambar (pola sama seperti marker-based DxAddPicture di
                            // atas) daripada menghitung ulang lebar kolom manual.
                            IList<DevExpress.Spreadsheet.CellRange> signMerges = sheet[tableRow, tandaTanganCol].GetMergedRanges();
                            DevExpress.Spreadsheet.CellRange signRange = signMerges.Count > 0
                                ? signMerges[0]
                                : sheet.Range.FromLTRB(tandaTanganCol, tableRow, tandaTanganCol + 2, tableRow + rowSpan - 1);
                            DxAddPicture(sheet, signPath, signRange);
                        }
                    }
                }
                else
                {
                    DxSetCellValueBlackFontLeftMiddleAligned(sheet[tableRow, namaCol], "(Div. Head not assigned)");
                }

                tableRow += rowSpan;
            }
        }

        // Mode penanda DCS_ (opsi B, 2026-11-06) - konvensi & logika tulis ada di
        // Services/TemplateMarkerService. Di sini cuma pemetaan kotak -> orang
        // berdasarkan data approval dokumen.
        private void DcsWriteMarkedFields(
            DevExpress.Spreadsheet.Workbook workbook,
            DevExpress.Spreadsheet.Worksheet sheet,
            DocumentMaintenance documentMaintenance,
            IList<ApprovalDetail> approvalDetails,
            User creator,
            int approverSeqOffset,
            string webRootPath)
        {
            var userCache = new Dictionary<string, User>(StringComparer.OrdinalIgnoreCase);
            User GetUser(string username)
            {
                if (string.IsNullOrEmpty(username)) return null;
                if (!userCache.TryGetValue(username, out User u))
                {
                    u = UserRepo.Instance.GetByKey(new User { USERNAME = username }, db);
                    userCache[username] = u;
                }
                return u;
            }

            ApprovalDetail ApproverAtStep(int step) =>
                approvalDetails.FirstOrDefault(x => x.WORKFLOW_SEQ == step + approverSeqOffset);

            // Kotak jabatan yang ada di sheet ini - kalau jabatan PEMBUAT punya kotak POS-nya
            // sendiri, pembuat ditulis di sana dan kotak DIBUAT diberi "-" (sama seperti
            // aturan TARGET_POSITION_ID di jalur ROW/COL).
            var boxPositionIds = Services.TemplateMarkerService.Collect(workbook, sheet).Keys
                .Select(k => k.Contains('_') ? k.Substring(k.IndexOf('_') + 1) : k)
                .Select(Services.TemplateMarkerService.PositionIdOfBox)
                .Where(id => id != null)
                .ToHashSet();
            bool creatorHasPositionBox = creator?.POSITION_ID != null && boxPositionIds.Contains(creator.POSITION_ID);

            // Kotak SIGN berisi tanda tangan elektronik (2026-11-06), bukan gambar SIGNATURE_PATH.
            // signKind/signRef menunjuk tanda tangan itu; signKind null = belum ditandatangani.
            Services.TemplateMarkerService.BoxFill Fill(User person, string signKind, string signRef) => person == null ? null : new Services.TemplateMarkerService.BoxFill
            {
                FullName = Services.UserDocumentName.Of(db, person),
                PositionName = person.POSITION_NAME,
                SignatureFullPath = signKind == null ? null : SignatureImage(documentMaintenance.DOCUMENT_TRANSACTION_ID, signKind, signRef),
            };
            Services.TemplateMarkerService.BoxFill FillCreator() => Fill(creator, Services.SignatureService.KindCreator, "");

            Services.TemplateMarkerService.BoxFill Resolve(string boxKey)
            {
                int? boxPositionId = Services.TemplateMarkerService.PositionIdOfBox(boxKey);

                // Tanda tangan pembuat selalu tampil; approver hanya kalau langkahnya sudah Approved.
                if (boxKey == "DIBUAT") return creatorHasPositionBox ? null : FillCreator();
                if (boxPositionId != null && creatorHasPositionBox && creator.POSITION_ID == boxPositionId) return FillCreator();

                ApprovalDetail approval = null;
                if (boxKey == "DIPERIKSA") approval = ApproverAtStep(1);
                else if (boxKey == "DISETUJUI") approval = ApproverAtStep(2);
                else if (boxKey == "LAST") approval = approvalDetails.OrderByDescending(x => x.WORKFLOW_SEQ).FirstOrDefault();
                else if (boxKey.StartsWith("STEP") && int.TryParse(boxKey.Substring(4), out int step)) approval = ApproverAtStep(step);
                else if (boxPositionId != null)
                {
                    approval = approvalDetails
                        .OrderBy(x => x.WORKFLOW_SEQ)
                        .FirstOrDefault(x => GetUser(x.APPROVER)?.POSITION_ID == boxPositionId);

                    // An appointed position (Ketua P2K3 ..., Management System P4, 2026-11-20) is nobody's
                    // structural position: its box takes the step signed by a holder of that appointment,
                    // and prints the role name instead of the holder's own position.
                    if (approval == null)
                    {
                        foreach (ApprovalDetail appointedStep in approvalDetails.OrderBy(x => x.WORKFLOW_SEQ))
                        {
                            string roleName = Services.AppointmentService.HeldPositionName(db, appointedStep.APPROVER, boxPositionId.Value);
                            if (roleName == null) continue;
                            var fill = Fill(GetUser(appointedStep.APPROVER),
                                "1".Equals(appointedStep.STATUS) ? Services.SignatureService.KindApproval : null,
                                appointedStep.APPROVAL_DETAIL_ID?.ToString());
                            if (fill != null) fill.PositionName = roleName;
                            return fill;
                        }
                    }
                }

                return approval == null ? null : Fill(GetUser(approval.APPROVER),
                    "1".Equals(approval.STATUS) ? Services.SignatureService.KindApproval : null,
                    approval.APPROVAL_DETAIL_ID?.ToString());
            }

            Services.TemplateMarkerService.Write(workbook, sheet, documentMaintenance, Resolve);
        }

        // ---------- Tanda tangan elektronik (request Hendra 2026-11-06) ----------
        // Pengganti gambar tanda tangan upload: tanda tangan digambar / diketik saat
        // Save (pembuat), Approve, dan Mengetahui, disimpan per dokumen + langkah di
        // TB_R_SIGNATURE (Services/SignatureService), lalu dirender ke kotak tanda
        // tangan di sini. Kotak tetap kosong kalau belum ditandatangani.

        /// <summary>Path PNG tanda tangan elektronik, atau null kalau belum ditandatangani.</summary>
        private string SignatureImage(int? documentTransactionId, string kind, string refKey)
        {
            if (documentTransactionId == null) return null;
            Services.SignatureService.Record signature = Services.SignatureService.Load(db, kind, documentTransactionId.Value, refKey);
            return signature == null ? null : Services.SignatureService.RenderPng(signature.Method, signature.Data, signature.Font,
                signature.Method == Services.SignatureService.MethodQr ? QrVerifyBaseUrl() : null);
        }

        // Level 4 (Checksheet / Form) documents are approved without signatures: no signature
        // dialog, no DCS_ markers required, and the form is printed exactly as uploaded
        // (decision Hendra 2026-11-09).
        public const int UnsignedLevel = 4;

        private bool IsUnsignedCategory(int? documentId)
        {
            if (documentId == null) return false;
            DocumentMaster category = documentMasterRepo.GetByKey(new DocumentMaster { DOCUMENT_ID = documentId }, db);
            return category?.LEVEL == UnsignedLevel;
        }

        // Address put in QR links: the configured server address, or the one this request came in on.
        private string QrVerifyBaseUrl()
        {
            string configured = Services.SignatureService.VerifyBaseUrl(db);
            return !string.IsNullOrWhiteSpace(configured) ? configured.Trim() : Request.Scheme + "://" + Request.Host.Value;
        }

        private Services.SignatureService.Input SignatureFromRequest() => !Request.HasFormContentType ? null : new Services.SignatureService.Input
        {
            Method = Request.Form["SIGN_METHOD"],
            Data = Request.Form["SIGN_DATA"],
            Font = Request.Form["SIGN_FONT"],
        };

        /// <summary>
        /// Simpan tanda tangan dari form untuk user yang sedang login. null = berhasil,
        /// selain itu pesan kesalahan (pemanggil membatalkan transaksinya).
        /// </summary>
        private string SaveSignature(Services.SignatureService.Input input, string kind, int documentTransactionId, string refKey)
        {
            DocumentMaintenance document = documentMaintenanceRepo
                .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentTransactionId }, null, db, 1, 1)
                .FirstOrDefault();

            // Level 4 (Checksheet / Form): approval tanpa tanda tangan (keputusan Hendra 2026-11-09).
            if (IsUnsignedCategory(document?.DOCUMENT_ID)) return null;

            string error = Services.SignatureService.Validate(input, Services.SignatureService.ActiveMethod(db))
                ?? Services.SignatureService.Prepare(db, input, GetLoginUsername(), Environment.WebRootPath);
            if (error != null) return error;

            string fileHash = document?.FILE_PATH == null ? null
                : Services.SignatureService.FileHash(DMS.Services.UploadPath.Root + document.FILE_PATH.Trim());

            var (ok, message) = Services.SignatureService.Save(db, kind, documentTransactionId, refKey, GetLoginUsername(), input,
                HttpContext.Connection.RemoteIpAddress?.ToString(), Request.Headers["User-Agent"].ToString(), fileHash);
            return ok ? null : message;
        }

        private void DxAddPicture(DevExpress.Spreadsheet.Worksheet sheet, string imagePath, int rowStart, int colStart, int mergeCellCol, int mergeCellRow)
        {
            DevExpress.Spreadsheet.CellRange targetRange = sheet.Range.FromLTRB(colStart, rowStart, colStart + mergeCellCol - 1, rowStart + mergeCellRow - 1);
            DxAddPicture(sheet, imagePath, targetRange);
        }

        // Overload dipakai jalur marker (Named Range) - area gambar sudah didapat
        // langsung dari range marker-nya, tidak perlu dihitung dari rowStart/mergeCell.
        private void DxAddPicture(DevExpress.Spreadsheet.Worksheet sheet, string imagePath, DevExpress.Spreadsheet.CellRange targetRange)
            => Services.TemplateMarkerService.AddPicture(sheet, imagePath, targetRange);

        // Shown inside the document viewer instead of the application error page (2026-12-09)
        private IActionResult DocumentNotFoundPage()
        {
            Response.StatusCode = (int)HttpStatusCode.NotFound;
            return Content(PreviewMessagePage("Document not found",
                "The file for this document is not available. Please contact Document Control.", info: true), "text/html; charset=utf-8");
        }

        private IActionResult DocumentMessagePage(string title, string message) =>
            Content(PreviewMessagePage(title, (message ?? "").Replace("ERROR: ", "")), "text/html; charset=utf-8");

        // Halaman pesan sederhana untuk tab preview dokumen (dibuka di tab baru, tanpa layout).
        private static string PreviewMessagePage(string title, string message, bool info = false)
        {
            string enc(string s) => System.Net.WebUtility.HtmlEncode(s);
            return "<!doctype html><html lang=\"id\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
                + "<title>" + enc(title) + "</title>"
                + "<style>body{margin:0;font-family:Inter,Segoe UI,Arial,sans-serif;background:#F5F7FA;color:#1F2933;display:flex;align-items:center;justify-content:center;min-height:100vh;padding:16px;box-sizing:border-box}"
                + ".box{max-width:560px;background:#fff;border:1px solid #E4E7EB;border-left:4px solid " + (info ? "#2E75B6" : "#D64545") + ";border-radius:8px;padding:24px}"
                + "h1{font-size:18px;margin:0 0 8px}p{font-size:14px;line-height:1.6;margin:0}</style></head>"
                + "<body><div class=\"box\"><h1>" + enc(title) + "</h1><p>" + enc(message) + "</p></div></body></html>";
        }

        /// <summary>
        /// Validasi file Excel yang di-upload terhadap konfigurasi TB_M_EXCEL_TEMPLATE.
        /// Mengembalikan pesan error yang jelas jika konfigurasi tidak lengkap
        /// (supaya ditolak di awal, bukan menghasilkan PDF pengesahan kosong),
        /// atau null jika valid / tidak relevan (bukan file Excel).
        /// </summary>
        /// <summary>The uploaded file run through TemplateAutoMarkService against its category template.</summary>
        private (Services.TemplateAutoMarkService.Result Result, byte[] Marked) AutoMarkUpload(IFormFile file, int? documentId)
        {
            byte[] original;
            using (var ms = new MemoryStream())
            {
                file.CopyTo(ms);
                original = ms.ToArray();
            }
            string templatePath = Services.TemplateAutoMarkService.CategoryTemplatePath(db, Environment.WebRootPath, documentId);
            return Services.TemplateAutoMarkService.MarkFile(original, Path.GetExtension(file.FileName).ToLowerInvariant(), templatePath);
        }

        private string ValidateTemplateConfiguration(IFormFile file, int? documentId, out byte[] autoMarkedFile)
        {
            autoMarkedFile = null;
            string extension = Path.GetExtension(file.FileName).ToLower();
            if (extension != ".xls" && extension != ".xlsx") return null;
            if (documentId == null) return null;
            if (IsUnsignedCategory(documentId)) return null;   // Level 4: dicetak apa adanya

            ISheet coverSheet;
            bool hasDcsMarkers = false;
            try
            {
                using (var stream = file.OpenReadStream())
                {
                    IWorkbook workbook = extension.Equals(".xlsx")
                        ? new XSSFWorkbook(stream)
                        : (IWorkbook)new HSSFWorkbook(stream);
                    coverSheet = workbook.GetSheetAt(0);
                    for (int i = 0; i < workbook.NumberOfNames && !hasDcsMarkers; i++)
                    {
                        hasDcsMarkers = workbook.GetNameAt(i).NameName?.StartsWith(Services.TemplateMarkerService.Prefix, StringComparison.OrdinalIgnoreCase) == true;
                    }
                }
            }
            catch (Exception)
            {
                return "File Excel tidak dapat dibaca. Pastikan file tidak rusak dan formatnya sesuai (" + extension + ").";
            }

            // Posisi pengesahan dibaca dari penanda DCS_ di file itu sendiri. File tanpa
            // penanda ditolak (keputusan Hendra 2026-11-09) - kecuali SPR, yang masih
            // memakai tata letak khusus + konfigurasi ROW/COL di bawah.
            if (hasDcsMarkers) return null;
            if (Services.TemplateMarkerService.RequiresMarkers(documentId))
            {
                // An old file without markers gets them from the category template when every
                // label is found in it; otherwise it is refused, naming what is missing (2026-12-10).
                var marked = AutoMarkUpload(file, documentId);
                if (marked.Result.Ok)
                {
                    autoMarkedFile = marked.Marked;
                    return null;
                }
                return marked.Result.FailureMessage();
            }

            int orientation = coverSheet.PrintSetup.Landscape ? 1 : 0;
            string orientationName = orientation == 1 ? "Landscape" : "Portrait";

            IList<ExcelTemplateMaster> templates = documentMasterRepo
                .SearchTemplate(new ExcelTemplateMaster { DOCUMENT_ID = documentId }, db);

            if (templates.Count == 0)
            {
                return "Konfigurasi template Excel untuk jenis dokumen ini belum terdaftar, "
                    + "sehingga data pengesahan tidak akan tercetak di PDF. "
                    + "Hubungi administrator untuk melengkapi konfigurasi template terlebih dahulu.";
            }

            var matchingOrientation = templates.Where(x => x.SHEET_ORIENTATION == orientation).ToList();
            if (matchingOrientation.Count == 0)
            {
                var availableOrientations = string.Join(", ", templates
                    .Select(x => x.SHEET_ORIENTATION == 1 ? "Landscape" : "Portrait")
                    .Distinct());

                return "Sheet \"" + coverSheet.SheetName + "\" berorientasi " + orientationName
                    + ", tetapi konfigurasi template jenis dokumen ini hanya tersedia untuk orientasi "
                    + availableOrientations + ". "
                    + "Gunakan template dengan orientasi yang sesuai, atau minta administrator melengkapi konfigurasinya.";
            }

            bool anyDigitalSign = templates.Any(x => "DIGITAL_SIGN".Equals(x.FIELD_NAME));
            bool matchingDigitalSign = matchingOrientation.Any(x => "DIGITAL_SIGN".Equals(x.FIELD_NAME));
            if (anyDigitalSign && !matchingDigitalSign)
            {
                return "Konfigurasi kolom tanda tangan (DIGITAL_SIGN) untuk orientasi " + orientationName
                    + " belum terdaftar pada jenis dokumen ini, sehingga kolom PIC akan kosong di PDF. "
                    + "Minta administrator melengkapi konfigurasinya terlebih dahulu.";
            }

            return null;
        }

        /// <summary>
        /// Parse string tanggal dari database dan format ke "dd-MMM-yy" dalam Bahasa Indonesia.
        /// </summary>
        private string ParseAndFormatDate(string rawDate)
        {
            DateTime date = DateTime.ParseExact(
                rawDate,
                "M/d/yyyy h:mm:ss tt",
                CultureInfo.InvariantCulture);

            return date.ToString("dd-MMM-yy", new CultureInfo("id-ID"));
        }

        //public string pengesahanModifiedfileName(string webRootPath, string filePath, DocumentMaintenance documentMaintenanceParam)
        //{
        //    DocumentMaintenance documentMaintenance = documentMaintenanceRepo.Search(documentMaintenanceParam, null, db, 1, 1).FirstOrDefault();
        //    if (documentMaintenance == null)
        //    {
        //        documentMaintenance = documentMaintenanceRepo.SearchHistoryToMaintenance(documentMaintenanceParam, GetLoginUsername(), db, 1, 1).FirstOrDefault();
        //    }

        //    if (documentMaintenance != null)
        //    {
        //        IList<ApprovalDetail> approvalDetails = approvalRepo.GetApprovalDetail((int)documentMaintenance.APPROVAL_ID, db, null, null);

        //        string[] split = filePath.Split("/");
        //        string fileName = split[4];
        //        string extension = GetFileExtension(fileName);
        //        string fullPath = webRootPath + filePath;
        //        string outputFileName = "/Upload/ATTACHMENT/DOCUMENT_TEMP/TEMP_" + fileName;
        //        string outputFullPath = webRootPath + outputFileName;

        //        IWorkbook workbook;
        //        using (FileStream fileStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read))
        //        {
        //            if (extension.Equals("xlsx"))
        //            {
        //                workbook = new XSSFWorkbook(fileStream);
        //            }
        //            else
        //            {
        //                workbook = new HSSFWorkbook(fileStream);
        //            }
        //        }

        //        IList<ExcelTemplateMaster> excelTemplateMasters = documentMasterRepo.SearchTemplate(new ExcelTemplateMaster { DOCUMENT_ID = documentMaintenance.DOCUMENT_ID }, db);

        //        if (excelTemplateMasters.Count() > 0)
        //        {
        //            int sheetPosition = 0;
        //            int selectedSheetPosition = 0;
        //            foreach (ISheet oISheet in workbook)
        //            {
        //                // Get the PrintSetup object
        //                IPrintSetup printSetup = oISheet.PrintSetup;

        //                // Check the orientation
        //                int orientation = printSetup.Landscape ? 1 : 0; //1 = landscape, 0 = potrait

        //                IList<ExcelTemplateMaster> excelTemplateMastersBySheet = excelTemplateMasters.Where(x => x.SHEET_ORIENTATION == orientation).ToList();

        //                int CHECK_SHEET_POSITION = excelTemplateMastersBySheet.Where(x => x.CHECK_SHEET_POSITION == 1).Count();
        //                if (CHECK_SHEET_POSITION > 0)
        //                {
        //                    int SHEET_POSITION = excelTemplateMastersBySheet.Where(x => x.SHEET_POSITION == sheetPosition).Count();
        //                    if (SHEET_POSITION > 0)
        //                    {
        //                        selectedSheetPosition = sheetPosition;
        //                    }

        //                    excelTemplateMastersBySheet = excelTemplateMastersBySheet.Where(x => x.SHEET_POSITION == selectedSheetPosition).ToList();
        //                }

        //                foreach (ExcelTemplateMaster template in excelTemplateMastersBySheet)
        //                {
        //                    if (oISheet != null)
        //                    {
        //                        IRow oIRow;
        //                        NPOI.SS.UserModel.ICell oICell;

        //                        if (template.TYPE == 1)
        //                        {
        //                            PropertyInfo propertyInfo = documentMaintenance.GetType().GetProperty(template.FIELD_NAME);
        //                            if (propertyInfo.GetValue(documentMaintenance) != null)
        //                            {
        //                                oIRow = oISheet.GetRow((int)template.ROW);
        //                                oICell = oIRow.GetCell((int)template.COL);
        //                                oICell.SetCellValue(propertyInfo.GetValue(documentMaintenance).ToString());
        //                            }
        //                        }

        //                        if (template.TYPE == 2)
        //                        {
        //                            if (approvalDetails.Count() > 0)
        //                            {
        //                                if (template.FIELD_NAME.Equals("DIGITAL_SIGN"))
        //                                {
        //                                    int i = (int)template.COL;
        //                                    foreach (ApprovalDetail approvalDetail in approvalDetails)
        //                                    {
        //                                        User user = UserRepo.Instance.GetByKey(new User { USERNAME = approvalDetail.APPROVER }, db);
        //                                        if (user != null)
        //                                        {
        //                                            oIRow = oISheet.GetRow((int)template.ROW);
        //                                            oICell = oIRow.GetCell(i);
        //                                            oICell.SetCellValue(approvalDetail.LABEL);

        //                                            oIRow = oISheet.GetRow((int)((int)template.ROW + template.MERGE_CELL_ROW + 1));
        //                                            oICell = oIRow.GetCell(i);
        //                                            oICell.SetCellValue(user.FULL_NAME);

        //                                            if (approvalDetail.STATUS != null && approvalDetail.STATUS.Equals("1"))
        //                                            {
        //                                                string signFullPath = webRootPath + user.FILE_PATH;

        //                                                if (System.IO.File.Exists(signFullPath))
        //                                                {
        //                                                    byte[] bytes = System.IO.File.ReadAllBytes(signFullPath);
        //                                                    int pictureIndex = workbook.AddPicture(bytes, NPOI.SS.UserModel.PictureType.PNG);

        //                                                    if (extension.Equals("xlsx"))
        //                                                    {
        //                                                        XSSFClientAnchor anchor = new XSSFClientAnchor();
        //                                                        anchor.Row1 = (int)template.ROW + 1;
        //                                                        anchor.Col1 = i;

        //                                                        XSSFDrawing patriarch = (XSSFDrawing)oISheet.CreateDrawingPatriarch();
        //                                                        XSSFPicture picture = (XSSFPicture)patriarch.CreatePicture(anchor, pictureIndex);

        //                                                        // Resize the picture to fit within the column width
        //                                                        picture.Resize((double)template.MERGE_CELL_COL, (double)template.MERGE_CELL_ROW);
        //                                                    }
        //                                                    else
        //                                                    {
        //                                                        HSSFClientAnchor anchor = new HSSFClientAnchor();
        //                                                        anchor.Row1 = (int)template.ROW + 1;
        //                                                        anchor.Col1 = i;

        //                                                        HSSFPatriarch patriarch = oISheet.CreateDrawingPatriarch() as HSSFPatriarch;
        //                                                        HSSFPicture picture = patriarch.CreatePicture(anchor, pictureIndex) as HSSFPicture;

        //                                                        // Resize the picture to fit within the column width
        //                                                        picture.Resize((double)template.MERGE_CELL_COL, (double)template.MERGE_CELL_ROW);
        //                                                    }
        //                                                }
        //                                            }
        //                                        }

        //                                        i = (int)(i - template.MERGE_CELL_COL);
        //                                    }
        //                                }
        //                            }
        //                        }

        //                        if (template.TYPE == 3)
        //                        {
        //                            oIRow = oISheet.GetRow((int)template.ROW);
        //                            oICell = oIRow.GetCell((int)template.COL);
        //                            oICell.SetCellValue("-");

        //                            if (template.FIELD_NAME.Equals("DOCUMENT_REVISION_0_DATE"))
        //                            {
        //                                PropertyInfo propertyInfo = documentMaintenance.GetType().GetProperty(template.FIELD_NAME);
        //                                if (propertyInfo.GetValue(documentMaintenance) != null)
        //                                {
        //                                    DateTime date = DateTime.ParseExact(propertyInfo.GetValue(documentMaintenance).ToString(), "M/d/yyyy h:mm:ss tt", CultureInfo.InvariantCulture);
        //                                    CultureInfo culture = new CultureInfo("id-ID"); // Indonesian culture
        //                                    string formattedDate = date.ToString("dd-MMM-yy", culture);

        //                                    oIRow = oISheet.GetRow((int)template.ROW);
        //                                    oICell = oIRow.GetCell((int)template.COL);
        //                                    oICell.SetCellValue(formattedDate);
        //                                }
        //                            }

        //                            if (template.FIELD_NAME.Equals("DOCUMENT_DATE"))
        //                            {
        //                                PropertyInfo propertyInfo = documentMaintenance.GetType().GetProperty(template.FIELD_NAME);
        //                                PropertyInfo revisionPropertyInfo = documentMaintenance.GetType().GetProperty("REVISION");
        //                                if (propertyInfo.GetValue(documentMaintenance) != null)
        //                                {
        //                                    if (revisionPropertyInfo.GetValue(documentMaintenance) != null)
        //                                    {
        //                                        if (revisionPropertyInfo.GetValue(documentMaintenance).ToString() != "0")
        //                                        {
        //                                            DateTime date = DateTime.ParseExact(propertyInfo.GetValue(documentMaintenance).ToString(), "M/d/yyyy h:mm:ss tt", CultureInfo.InvariantCulture);
        //                                            CultureInfo culture = new CultureInfo("id-ID"); // Indonesian culture
        //                                            string formattedDate = date.ToString("dd-MMM-yy", culture);

        //                                            oIRow = oISheet.GetRow((int)template.ROW)?? oISheet.CreateRow((int)template.ROW);
        //                                            //oIRow = oISheet.GetRow((int)template.ROW);
        //                                            //oICell = oIRow.GetCell((int)template.COL);
        //                                            oICell = oIRow.GetCell((int)template.COL)?? oIRow.CreateCell((int)template.COL);
        //                                            oICell.SetCellValue(formattedDate);
        //                                        }
        //                                    }
        //                                }
        //                            }
        //                        }
        //                    }
        //                }

        //                sheetPosition++;
        //            }

        //            if (extension.Equals("xlsx"))
        //            {
        //                XSSFFormulaEvaluator.EvaluateAllFormulaCells(workbook);
        //            }
        //            else
        //            {
        //                HSSFFormulaEvaluator.EvaluateAllFormulaCells(workbook);
        //            }

        //            using (FileStream fileStream = new FileStream(outputFullPath, FileMode.Create, FileAccess.Write))
        //            {
        //                workbook.Write(fileStream);
        //            }

        //            return outputFileName;
        //        }
        //    }

        //    return null;
        //}

        static string GetFileExtension(string filename)
        {
            if (string.IsNullOrWhiteSpace(filename))
                return null;

            // Get the file extension using Path.GetExtension
            string extension = Path.GetExtension(filename);

            // Check if the extension contains a dot and remove it if present
            if (!string.IsNullOrEmpty(extension) && extension[0] == '.')
                extension = extension.Substring(1);

            return extension;
        }

        //public JsonResult printAttachment(DocumentMaintenance documentMaintenance, string type)
        //{
        //    DBResult result;

        //    try
        //    {
        //        DocumentLog documentLog = new DocumentLog
        //        {
        //            DOCUMENT_TRANSACTION_ID = documentMaintenance.DOCUMENT_TRANSACTION_ID,
        //            LOG_TYPE = "2"
        //        };

        //        result = insertDocumentLog(documentLog, type);
        //        if (!result.status)
        //        {
        //            Response.StatusCode = (int)HttpStatusCode.InternalServerError;
        //            ViewBag.ErrorMessage = result.message;
        //            return Json(new { status = false, message = ViewBag.ErrorMessage });
        //        }

        //        string webRootPath = Environment.WebRootPath;
        //        string fullPath = webRootPath + documentMaintenance.FILE_PATH;

        //        if (!System.IO.File.Exists(fullPath))
        //        {
        //            ViewBag.ErrorMessage = "File Not Found";
        //            return Json(new { status = false, message = ViewBag.ErrorMessage });
        //        }

        //        string[] split = documentMaintenance.FILE_PATH.Split("/");
        //        string fileName = split[4];
        //        string extension = GetFileExtension(fileName);
        //        string pengesahanModifiedfileNames, finalPath;

        //        if (extension.Equals("pdf"))
        //        {
        //            string outputFileName = "/Upload/ATTACHMENT/DOCUMENT_TEMP/TEMP_" + fileName;
        //            string outputFullPath = webRootPath + outputFileName;

        //            if (System.IO.File.Exists(outputFullPath))
        //            {
        //                System.IO.File.Delete(outputFullPath);
        //            }

        //            // Copy the source file to the destination folder
        //            System.IO.File.Copy(fullPath, outputFullPath);


        //            pengesahanModifiedfileNames = outputFileName;
        //        } 
        //        else
        //        {
        //            // cek cache dulu
        //            string cachedPdfRelative = "/Upload/ATTACHMENT/DOCUMENT_TEMP/TEMP_"
        //                + fileName.Replace("." + extension, ".pdf");
        //            string cachedPdfFullPath = webRootPath + cachedPdfRelative;

        //            if (System.IO.File.Exists(cachedPdfFullPath))
        //            {
        //                // Cache hit 
        //                if (type == "3")
        //                    AddWatermark(cachedPdfFullPath, cachedPdfFullPath, "CONTROLLED COPY");

        //                return Json(new { status = true, data = cachedPdfRelative });
        //            }
        //            // end

        //            pengesahanModifiedfileNames = pengesahanModifiedfileName(webRootPath, documentMaintenance.FILE_PATH, documentMaintenance);
        //            string pengesahanModifiedFullPath = webRootPath + pengesahanModifiedfileNames;
        //            if (pengesahanModifiedfileNames == null)
        //            {
        //                ViewBag.ErrorMessage = "Error when modifying pengesahan header";
        //                return Json(new { status = false, message = ViewBag.ErrorMessage });
        //            }

        //            split = pengesahanModifiedfileNames.Split("/");
        //            fileName = split[4];
        //            extension = GetFileExtension(fileName);

        //            result = ConvertToPdf(pengesahanModifiedFullPath, pengesahanModifiedFullPath);
        //            if (!result.status)
        //            {
        //                ViewBag.ErrorMessage = result.message;
        //                return Json(new { status = false, message = ViewBag.ErrorMessage });
        //            }

        //            if (System.IO.File.Exists(pengesahanModifiedFullPath))
        //            {
        //                System.IO.File.Delete(pengesahanModifiedFullPath);
        //            }

        //            pengesahanModifiedfileNames = pengesahanModifiedfileNames.Replace(extension, "pdf");
        //        }

        //        finalPath = webRootPath + pengesahanModifiedfileNames;

        //        if (type == "3")
        //        {
        //            AddWatermark(finalPath, finalPath, "CONTROLLED COPY");
        //        }

        //        return Json(new { status = true, data = pengesahanModifiedfileNames });
        //    }
        //    catch (Exception ex)
        //    {
        //        ViewBag.ErrorMessage = ex.Message;
        //        return Json(new { status = false, message = ViewBag.ErrorMessage });
        //    }
        //}

        //update approval - Hafidz Ezio
        public JsonResult GetApprovalHeader(int approvalId)
        {
            try
            {
                var result = approvalRepo.GetApprovalHeader(approvalId, db);
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetApprovalDetail(int approvalId)
        {
            try
            {
                var result = approvalRepo.GetApprovalDetail(approvalId, db, null, null);
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetApprovalHistoryDetail(ApprovalDetail data)
        {
            try
            {
                var result = approvalRepo.GetApprovalHistoryDetail(data, db, null, null);
                result = result.Where(x => x.REMARK != null).ToList();
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public async Task<JsonResult> ApproveRejectAsync(int approvalId, int workflowSeq, string approver, string remark, string mode, DocumentMaintenance documentMaintenance)
        {
            JsonResult denied = DenyUnlessApprover(approver);
            if (denied != null)
            {
                return denied;
            }

            DBResult result;
            string webRootPath = Environment.WebRootPath;

            string module = "Document Maintenance";
            string location = "DocumentMaintenance/ApproveReject";
            string function = "Approve Approval";

            if (mode != "approve")
            {
                function = "Reject Approval";
            }

            LogHeader logH = new LogHeader();
            logH.MODULE = module;
            logH.FUNCTION = function;

            long processid = logRepo.StartLog(logH, location, GetLoginUsername(), db);

            try
            {
                db.Database.BeginTransaction();

                if (mode == "approve")
                {
                    IList<ApprovalDetail> approvalDetails = approvalRepo.GetApprovalDetail(approvalId, db, null, null);

                    if (approvalDetails.Count > 0)
                    {
                        // Tanda tangan elektronik approver (2026-11-06) - wajib, disimpan
                        // dalam transaksi yang sama dengan approve-nya.
                        ApprovalDetail signedStep = approvalDetails.FirstOrDefault(x => x.WORKFLOW_SEQ == workflowSeq);
                        string signatureError = signedStep?.APPROVAL_DETAIL_ID == null || documentMaintenance.DOCUMENT_TRANSACTION_ID == null
                            ? "Approval step not found."
                            : SaveSignature(SignatureFromRequest(), Services.SignatureService.KindApproval,
                                (int)documentMaintenance.DOCUMENT_TRANSACTION_ID, signedStep.APPROVAL_DETAIL_ID.ToString());
                        if (signatureError != null)
                        {
                            db.Database.RollbackTransaction();
                            logRepo.WriteLog(processid, "3", "ERR", signatureError, location, GetLoginUsername(), db);
                            return Json(new { status = false, message = signatureError });
                        }

                        var max_seq = approvalDetails.Where(x => x.APPROVAL_ID == approvalId).Max(x => x.WORKFLOW_SEQ);

                        if (max_seq == workflowSeq)
                        {
                            // Related Division "Mengetahui" (SPR/SIPOCOR Level 2) sudah
                            // TIDAK bagian dari chain approval ini lagi (request Hendra
                            // 2026-08-20) - approval asli selesai di sini terlepas dari
                            // acknowledgment. Tapi dokumen baru benar-benar Approved (1)
                            // kalau semua Related Division juga sudah Mengetahui; kalau
                            // masih ada yang pending, dokumen masuk status antara
                            // "Waiting Acknowledgment" (6) dan efek-samping "selesai
                            // approval" (obsolete-control, cache PDF, email) ditunda
                            // sampai acknowledgment terakhir masuk lewat
                            // AcknowledgeRelatedDivisionAsync.
                            bool hasPendingAck = documentMaintenanceRepo.CountPendingRelatedDivisionAck((int)documentMaintenance.DOCUMENT_TRANSACTION_ID, db) > 0;

                            documentMaintenance.STATUS = hasPendingAck ? "6" : "1";
                            result = documentMaintenanceRepo.UpdateStatus(documentMaintenance, GetLoginUsername(), db);
                            if (!result.status)
                            {
                                db.Database.RollbackTransaction();
                                logRepo.WriteLog(processid, "3", "ERR", result.message, location, GetLoginUsername(), db);

                                return Json(new { status = false, message = result.message });
                            }

                            result = approvalRepo.Approve(approvalId, workflowSeq, approver, remark, GetLoginUsername(), db);

                            if (!result.status)
                            {
                                db.Database.RollbackTransaction();
                                logRepo.WriteLog(processid, "3", "ERR", result.message, location, GetLoginUsername(), db);

                                return Json(new { status = false, message = result.message });
                            }
                            else if (hasPendingAck)
                            {
                                SendApproveRejectEmail((int)documentMaintenance.DOCUMENT_TRANSACTION_ID, mode, remark, workflowSeq);
                                logRepo.WriteLog(processid, "1", "INF", "Approval chain completed; waiting on Related Division acknowledgment(s).", location, GetLoginUsername(), db);
                            }
                            else
                            {
                                FinalizeApproval(documentMaintenance, mode, remark, webRootPath, workflowSeq);
                                logRepo.WriteLog(processid, "1", "INF", result.message, location, GetLoginUsername(), db);
                            }
                        }
                        else
                        {
                            result = approvalRepo.Approve(approvalId, workflowSeq, approver, remark, GetLoginUsername(), db);

                            if (!result.status)
                            {
                                db.Database.RollbackTransaction();
                                logRepo.WriteLog(processid, "3", "ERR", result.message, location, GetLoginUsername(), db);

                                return Json(new { status = false, message = result.message });
                            }
                            else
                            {
                                DeleteDocumentCache(documentMaintenance, webRootPath);
                                SendApprovalEmailAsync((int)documentMaintenance.DOCUMENT_TRANSACTION_ID);
                                SendApproveRejectEmail((int)documentMaintenance.DOCUMENT_TRANSACTION_ID, mode, remark, workflowSeq);
                                logRepo.WriteLog(processid, "1", "INF", result.message, location, GetLoginUsername(), db);
                            }
                        }
                    }
                    else
                    {
                        db.Database.RollbackTransaction();
                        logRepo.WriteLog(processid, "3", "ERR", "Approval data not found", location, GetLoginUsername(), db);

                        return Json(new { status = false, message = "Approval data not found" });
                    }

                    db.Database.CommitTransaction();
                    logRepo.WriteLog(processid, "2", "INF", result.message, location, GetLoginUsername(), db);

                    return Json(result);
                }
                else
                {
                    documentMaintenance.STATUS = "2";
                    result = documentMaintenanceRepo.UpdateStatus(documentMaintenance, GetLoginUsername(), db);
                    if (!result.status)
                    {
                        db.Database.RollbackTransaction();
                        logRepo.WriteLog(processid, "3", "ERR", result.message, location, GetLoginUsername(), db);

                        return Json(new { status = false, message = result.message });
                    }
                    else
                    {
                        logRepo.WriteLog(processid, "1", "INF", result.message, location, GetLoginUsername(), db);
                    }

                    result = approvalRepo.Reject(approvalId, workflowSeq, approver, remark, GetLoginUsername(), db);

                    if (!result.status)
                    {
                        db.Database.RollbackTransaction();
                        logRepo.WriteLog(processid, "3", "ERR", result.message, location, GetLoginUsername(), db);

                        return Json(new { status = false, message = result.message });
                    }
                    DeleteDocumentCache(documentMaintenance, webRootPath);
                    SendApproveRejectEmail((int)documentMaintenance.DOCUMENT_TRANSACTION_ID, mode, remark, workflowSeq);

                    db.Database.CommitTransaction();
                    logRepo.WriteLog(processid, "2", "INF", result.message, location, GetLoginUsername(), db);

                    return Json(result);
                }
            }
            catch (Exception ex)
            {
                db.Database.RollbackTransaction();
                logRepo.WriteLog(processid, "4", "ERR", ex.Message, location, GetLoginUsername(), db);

                return Json(new { status = false, message = ex.Message });
            }
        }

        // Efek-samping "selesai approval" (obsolete-control revisi lama, hapus
        // cache PDF, email) - diekstrak dari ApproveRejectAsync (request Hendra
        // 2026-08-20) supaya bisa dipakai juga dari AcknowledgeRelatedDivisionAsync
        // saat acknowledgment TERAKHIR yang menaikkan dokumen ke Approved (dokumen
        // sempat "Waiting Acknowledgment" menunggu Related Division, bukan
        // langsung Approved di titik approval asli selesai).
        private void FinalizeApproval(DocumentMaintenance documentMaintenance, string mode, string remark, string webRootPath, int? workflowSeq = null)
        {
            // loginUser sengaja null di kedua Search di bawah - approver/Div Head
            // yang memproses ini belum tentu satu divisi/department dengan
            // dokumennya, dan Search men-scope hasil berdasarkan TB_M_USER_POS
            // loginUser kalau diisi (bisa membuat lookup ini salah kembalikan
            // null padahal dokumennya ada).
            DocumentMaintenance currentDocument = documentMaintenanceRepo
                .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentMaintenance.DOCUMENT_TRANSACTION_ID }, null, db, 1, 1)
                .FirstOrDefault();

            DocumentMaintenance previousRevision = currentDocument == null ? null : documentMaintenanceRepo
                .Search(new DocumentMaintenance { DOCUMENT_CODE = currentDocument.DOCUMENT_CODE, STATUS = "1" }, null, db, 1, 10)
                .FirstOrDefault(x => x.DOCUMENT_TRANSACTION_ID != documentMaintenance.DOCUMENT_TRANSACTION_ID);

            documentMaintenanceRepo.SupersedePreviousRevision(documentMaintenance, GetLoginUsername(), db);

            if (previousRevision != null)
            {
                //Cache PDF revisi lama jangan sampai terus disajikan sebagai
                //"CONTROLLED COPY" - hapus supaya request berikutnya regenerate
                //dengan watermark OBSOLETE (lihat ViewAttachment).
                DeleteDocumentCache(previousRevision, webRootPath);
            }

            DeleteDocumentCache(documentMaintenance, webRootPath);
            SendApproveRejectEmail((int)documentMaintenance.DOCUMENT_TRANSACTION_ID, mode, remark, workflowSeq);
        }

        // Panel "Related Division Acknowledgment" di modal Approval List - list
        // kosong (data.length == 0) berarti dokumen ini bukan SPR Level 2 / tidak
        // punya Related Division, JS-nya yang menyembunyikan section (request
        // Hendra 2026-08-20).
        public JsonResult GetRelatedDivisionAckStatus(int documentTransactionId)
        {
            try
            {
                IList<DocumentRelatedDivision> data = documentMaintenanceRepo.GetRelatedDivisionAckStatus(documentTransactionId, db);
                return Json(new { status = true, data = data });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // Aksi "Mengetahui" Div Head - TERPISAH dari ApproveRejectAsync, tidak ada
        // opsi reject (lihat sp_DocumentMaintenance_AcknowledgeRelatedDivision utk
        // alasan lengkapnya). Kalau ini acknowledgment terakhir DAN approval
        // aslinya sudah selesai lebih dulu (STATUS=6), naikkan ke Approved (1) dan
        // jalankan efek-samping "selesai approval" yang sama seperti approval biasa.
        [HttpPost]
        public JsonResult AcknowledgeRelatedDivisionAsync(int documentTransactionId, string divisionCode, string remark)
        {
            JsonResult denied = DenyWithoutLogin();
            if (denied != null)
            {
                return denied;
            }

            string webRootPath = Environment.WebRootPath;
            string location = "DocumentMaintenance/AcknowledgeRelatedDivision";

            LogHeader logH = new LogHeader { MODULE = "Document Maintenance", FUNCTION = "Acknowledge Related Division" };
            long processid = logRepo.StartLog(logH, location, GetLoginUsername(), db);

            try
            {
                db.Database.BeginTransaction();

                // Tanda tangan elektronik "Mengetahui" (2026-11-06) - wajib
                string signatureError = SaveSignature(SignatureFromRequest(), Services.SignatureService.KindAcknowledge, documentTransactionId, divisionCode);
                if (signatureError != null)
                {
                    db.Database.RollbackTransaction();
                    logRepo.WriteLog(processid, "3", "ERR", signatureError, location, GetLoginUsername(), db);
                    return Json(new { status = false, message = signatureError });
                }

                DBResult result = documentMaintenanceRepo.AcknowledgeRelatedDivision(documentTransactionId, divisionCode, GetLoginUsername(), db, out bool promotedToApproved);

                if (!result.status)
                {
                    db.Database.RollbackTransaction();
                    logRepo.WriteLog(processid, "3", "ERR", result.message, location, GetLoginUsername(), db);

                    return Json(new { status = false, message = result.message });
                }

                if (promotedToApproved)
                {
                    DocumentMaintenance documentMaintenance = documentMaintenanceRepo
                        .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentTransactionId }, null, db, 1, 1)
                        .FirstOrDefault();

                    if (documentMaintenance != null)
                    {
                        documentMaintenance.STATUS = "1";
                        DBResult statusResult = documentMaintenanceRepo.UpdateStatus(documentMaintenance, GetLoginUsername(), db);
                        if (!statusResult.status)
                        {
                            db.Database.RollbackTransaction();
                            logRepo.WriteLog(processid, "3", "ERR", statusResult.message, location, GetLoginUsername(), db);

                            return Json(new { status = false, message = statusResult.message });
                        }

                        FinalizeApproval(documentMaintenance, "approve", remark, webRootPath);
                    }
                }

                db.Database.CommitTransaction();
                logRepo.WriteLog(processid, "2", "INF", result.message, location, GetLoginUsername(), db);

                return Json(new { status = true, message = result.message, promotedToApproved = promotedToApproved });
            }
            catch (Exception ex)
            {
                db.Database.RollbackTransaction();
                logRepo.WriteLog(processid, "4", "ERR", ex.Message, location, GetLoginUsername(), db);

                return Json(new { status = false, message = ex.Message });
            }
        }

        public ActionResult DownloadPengesahan(DocumentMaintenance documentMaintenanceParam)
        {
            string webRootPath = Environment.WebRootPath;
            string fileName = @"Document/DocumentMaintenance/Pengesahan-Template.xlsx";
            string existingPdfPath = Path.Combine(webRootPath, fileName);
            string outputExcelFile = Path.Combine(webRootPath, @"Document/DocumentMaintenance/Pengesahan-Template-Output.xlsx");
            string outputPdfFile = Path.Combine(webRootPath, @"Document/DocumentMaintenance/Pengesahan-Template-Output.pdf");
            var memoryStream = new MemoryStream();

            IList<ApprovalDetail> approvalDetails = approvalRepo.GetApprovalDetail((int)documentMaintenanceParam.APPROVAL_ID, db, null, null);
            DocumentMaintenance documentMaintenance = documentMaintenanceRepo.Search(documentMaintenanceParam, null, db, 1, 1).FirstOrDefault();

            IWorkbook workbook;
            using (FileStream fileStream = new FileStream(existingPdfPath, FileMode.Open, FileAccess.Read))
            {
                workbook = new XSSFWorkbook(fileStream);
            }

            ICellStyle style = workbook.CreateCellStyle();
            //style.WrapText = true;
            ISheet sheet = workbook.GetSheetAt(0);

            float calculatedRowHeight = sheet.DefaultRowHeightInPoints * sheet.DefaultRowHeight / 256;
            float paddedRowHeight = calculatedRowHeight + 10.0f;

            IRow row = sheet.GetRow(2) ?? sheet.CreateRow(2);
            NPOI.SS.UserModel.ICell cell = row.GetCell(2) ?? row.CreateCell(2);
            cell.SetCellValue(documentMaintenance.DOCUMENT_TRANSACTION_NAME);

            row = sheet.GetRow(0) ?? sheet.CreateRow(0);
            cell = row.GetCell(2) ?? row.CreateCell(2);
            cell.SetCellValue(documentMaintenance.DOCUMENT_NAME);

            row = sheet.GetRow(6) ?? sheet.CreateRow(6);
            cell = row.GetCell(3) ?? row.CreateCell(3);
            cell.SetCellValue(documentMaintenance.DEPARTMENT_NAME);
            row.HeightInPoints = paddedRowHeight;

            row = sheet.GetRow(7) ?? sheet.CreateRow(7);
            cell = row.GetCell(3) ?? row.CreateCell(3);
            cell.SetCellValue(documentMaintenance.SECTION_NAME);
            row.HeightInPoints = paddedRowHeight;

            row = sheet.GetRow(7) ?? sheet.CreateRow(7);
            cell = row.GetCell(3) ?? row.CreateCell(3);
            cell.SetCellValue(documentMaintenance.SECTION_NAME);

            row = sheet.GetRow(5) ?? sheet.CreateRow(5);
            cell = row.GetCell(6) ?? row.CreateCell(6);
            cell.SetCellValue(documentMaintenance.DOCUMENT_CODE);

            int i = 4;
            foreach (ApprovalDetail approvalDetail in approvalDetails)
            {
                row = sheet.GetRow(0) ?? sheet.CreateRow(0);
                cell = row.GetCell(i) ?? row.CreateCell(i);
                cell.SetCellValue(approvalDetail.LABEL);

                row = sheet.GetRow(4) ?? sheet.CreateRow(4);
                cell = row.GetCell(i) ?? row.CreateCell(i);
                cell.SetCellValue(approvalDetail.APPROVER);

                // Dulu pakai approvalDetail.FILE_PATH (foto profil approver, ikut di-join
                // dari TB_M_USER.FILE_PATH oleh sp_Approval_GetDetail) - salah, itu bukan
                // tanda tangan. Ambil SIGNATURE_PATH dari user-nya langsung, sama seperti
                // pola yang sudah benar di GeneratePengesahanPdf (bug ditemukan 2026-08-12).
                User approverUser = UserRepo.Instance.GetByKey(new User { USERNAME = approvalDetail.APPROVER }, db);
                string anotherFullPath = approverUser != null && !string.IsNullOrEmpty(approverUser.SIGNATURE_PATH)
                    ? DMS.Services.UploadPath.Root + approverUser.SIGNATURE_PATH
                    : null;

                if (anotherFullPath != null && System.IO.File.Exists(anotherFullPath))
                {
                    byte[] anotherBytes = System.IO.File.ReadAllBytes(anotherFullPath);
                    int anotherPictureIndex = workbook.AddPicture(anotherBytes, NPOI.SS.UserModel.PictureType.PNG);

                    XSSFClientAnchor anotherAnchor = new XSSFClientAnchor();
                    anotherAnchor.Row1 = 1;
                    anotherAnchor.Col1 = i;

                    XSSFDrawing anotherDrawing = (XSSFDrawing)sheet.CreateDrawingPatriarch();
                    XSSFPicture anotherPicture = (XSSFPicture)anotherDrawing.CreatePicture(anotherAnchor, anotherPictureIndex);

                    // Resize the picture to fit within the column width
                    anotherPicture.Resize(1.3, 3.0);
                }

                i = i + 2;
            }

            using (FileStream fileStream = new FileStream(outputExcelFile, FileMode.Create, FileAccess.Write))
            {
                workbook.Write(fileStream);
            }

            DBResult result = ConvertToPdf(outputExcelFile, outputPdfFile);
            if (!result.status)
            {
                Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                ViewBag.ErrorMessage = result.message;
                return View("Error500");
            }

            return File(System.IO.File.ReadAllBytes(outputPdfFile), "application/pdf", "Pengesahan-Template.pdf");
        }

        static System.Security.SecureString SecureStringPassword(string password)
        {
            System.Security.SecureString securePassword = new System.Security.SecureString();
            foreach (char c in password)
            {
                securePassword.AppendChar(c);
            }
            return securePassword;
        }




        //Start Original Code
        public DBResult ConvertToPdf(string inputPath, string outputPath)
        {
            try
            {
                // Konversi Excel (xlsx/xls) -> PDF pakai DevExpress Spreadsheet Document API,
                // gantikan LibreOffice headless (soffice.exe --convert-to pdf).
                // Nama file output tetap sama seperti sebelumnya: <nama file input>.pdf,
                // ditaruh di folder outputPath (perilaku sama seperti versi LibreOffice).
                string outputPdfPath = System.IO.Path.Combine(
                    System.IO.Path.GetDirectoryName(outputPath),
                    System.IO.Path.GetFileNameWithoutExtension(inputPath) + ".pdf");

                using (var workbook = new DevExpress.Spreadsheet.Workbook())
                {
                    workbook.LoadDocument(inputPath);
                    workbook.ExportToPdf(outputPdfPath);
                }

                // DevExpress can silently produce a 0-page PDF for some source files
                // (seen with a complex multi-sheet SharePoint-synced workbook, Aug 2026)
                // without throwing - catch it here instead of caching/serving a blank
                // PDF that just shows as a black screen in the viewer.
                using (PdfDocument checkDoc = PdfReader.Open(outputPdfPath, PdfDocumentOpenMode.InformationOnly))
                {
                    if (checkDoc.PageCount == 0)
                    {
                        System.IO.File.Delete(outputPdfPath);
                        return new DBResult(false, "PDF conversion produced no pages. The source file's print area or sheet setup may not be supported - try re-saving it from Excel and upload again.");
                    }
                }

                return new DBResult(true, "File Converted");
            }
            catch (Exception ex)
            {
                return new DBResult(false, ex.Message);
            }
        }
        //End Original Code


        //custom by hendra
        [HttpGet]
        public JsonResult GetPdfPageCount(string filePath)
        {
            try
            {
                string webRootPath = Environment.WebRootPath;
                string[] split = filePath.Split("/");
                string fileName = split[4];
                string extension = GetFileExtension(fileName);

                // Cek cache PDF dulu
                string cachedPdf = DMS.Services.UploadPath.Root
                    + "/Upload/ATTACHMENT/DOCUMENT_TEMP/TEMP_"
                    + fileName.Replace("." + extension, ".pdf");

                string pdfPath = System.IO.File.Exists(cachedPdf)
                    ? cachedPdf
                    : Services.UploadPath.Resolve(webRootPath, filePath);

                if (!System.IO.File.Exists(pdfPath))
                    return Json(new { status = false, pageCount = 0 });

                using (var doc = PdfReader.Open(pdfPath, PdfDocumentOpenMode.ReadOnly))
                {
                    return Json(new { status = true, pageCount = doc.PageCount });
                }
            }
            catch (Exception ex)
            {
                return Json(new { status = false, pageCount = 0, message = ex.Message });
            }
        }

        public JsonResult printAttachment(DocumentMaintenance documentMaintenance,string type, int printCopy = 1)
        {
            JsonResult fileDeniedJson = FileAccessDeniedJson(db, documentMaintenance.FILE_PATH);
            if (fileDeniedJson != null) return fileDeniedJson;

            // Reference Access is view only (2026-11-18)
            if (Services.DocumentAccessService.IsReferenceOnlyFile(db, GetLoginUsername(), documentMaintenance.FILE_PATH))
                return Json(new { status = false, message = Services.DocumentAccessService.ReferenceOnlyMessage });

            DBResult result;
            try
            {
                result = insertDocumentLog(new DocumentLog
                {
                    DOCUMENT_TRANSACTION_ID = documentMaintenance.DOCUMENT_TRANSACTION_ID,
                    LOG_TYPE = "2"
                }, type);

                if (!result.status)
                    return Json(new { status = false, message = result.message });

                string webRootPath = Environment.WebRootPath;
                string fullPath = Services.UploadPath.Resolve(webRootPath, documentMaintenance.FILE_PATH);  // path dari request, dibatasi ke folder upload

                if (!System.IO.File.Exists(fullPath))
                    return Json(new { status = false, message = "File Not Found" });

                // Audit trail akses (2026-11-06)
                Services.DocumentAccessLogService.Log(db, HttpContext, Services.DocumentAccessLogService.Print,
                    documentMaintenance.DOCUMENT_TRANSACTION_ID, documentMaintenance.FILE_PATH, copies: printCopy);

                // Obsolete-control (Aug 2026): sama seperti ViewAttachment - dokumen yang
                // sudah disupersede tidak lagi punya baris live di TB_R_DOCUMENT, jadi kalau
                // tidak ketemu di sana berarti ini dokumen lama/obsolete. Sebelumnya print
                // tidak pernah cek ini, jadi dokumen obsolete bisa dicetak tanpa watermark
                // OBSOLETE sama sekali. loginUser sengaja null - ini cek eksistensi murni.
                DocumentMaintenance currentDocument = documentMaintenanceRepo
                    .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentMaintenance.DOCUMENT_TRANSACTION_ID }, null, db, 1, 1)
                    .FirstOrDefault();
                bool isObsolete = currentDocument == null;

                // Same stamps as ViewAttachment, see ResolveStamps.
                var (masterStampPath, controlledCopyStampPath, obsoleteStampPath) =
                    ResolveStamps(webRootPath, currentDocument, isObsolete, type, documentMaintenance.DOCUMENT_TRANSACTION_ID);
                var stampLayout = StampLayoutFor(currentDocument, documentMaintenance);

                // Same approval PDF as ViewAttachment (EnsureApprovalPdf), then a copy of this
                // request's own, stamped for it (concurrency, 2026-11-21): before, every print wrote
                // the shared TEMP_<name>_print_wm.pdf / _x<n>.pdf - and for a PDF source stamped
                // TEMP_<name>.pdf in place - so simultaneous prints and views mixed their stamps.
                result = CopyApprovalPdf(webRootPath, fullPath, documentMaintenance, "print", out string pengesahanModifiedfileNames);
                if (!result.status)
                    return Json(new { status = false, message = result.message });

                string printBaseName = System.IO.Path.GetFileNameWithoutExtension(fullPath);
                if (masterStampPath != null || controlledCopyStampPath != null || obsoleteStampPath != null)
                {
                    string stampedFullPath = DMS.Services.UploadPath.Root + pengesahanModifiedfileNames;
                    AddImageStamps(stampedFullPath, stampedFullPath, masterStampPath, controlledCopyStampPath, obsoleteStampPath, layout: stampLayout);
                }
                AddDocumentQr(DMS.Services.UploadPath.Root + pengesahanModifiedfileNames, stampLayout, documentMaintenance.DOCUMENT_TRANSACTION_ID);

                // ── Duplikasi halaman sesuai copy + watermark "COPY X of N" ──
                string sourcePdfPath = DMS.Services.UploadPath.Root + pengesahanModifiedfileNames;
                string finalRelativePath = pengesahanModifiedfileNames;

                if (printCopy >= 1 && System.IO.File.Exists(sourcePdfPath))
                {
                    // Kalau hanya 1 copy, tetap tambah watermark "COPY 1 of 1"
                    string multiCopyRelative = Services.PreviewFileService.NewWorkFile(printBaseName, "print");
                    string multiCopyPath = DMS.Services.UploadPath.Root + multiCopyRelative;

                    // Setup font resolver kalau belum
                    if (PdfSharp.Fonts.GlobalFontSettings.FontResolver is not CustomFontResolver)
                        PdfSharp.Fonts.GlobalFontSettings.FontResolver = new CustomFontResolver();

                    using (PdfDocument outputDoc = new PdfDocument())
                    using (PdfDocument inputDoc = PdfReader.Open(
                        sourcePdfPath, PdfDocumentOpenMode.Import))
                    {
                        for (int c = 0; c < printCopy; c++)
                        {
                            for (int p = 0; p < inputDoc.PageCount; p++)
                            {
                                // Import halaman
                                PdfPage page = outputDoc.AddPage(inputDoc.Pages[p]);

                                // Gambar watermark "COPY X of N" di setiap halaman
                                using (XGraphics gfx = XGraphics.FromPdfPage(page))
                                {
                                    // ── Teks watermark diagonal (merah transparan) ──
                                    string watermarkText = $"COPY {c + 1} of {printCopy}";
                                    XFont watermarkFont = new XFont("Arial", 60);
                                    XBrush watermarkBrush = new XSolidBrush(
                                        XColor.FromArgb(60, 255, 0, 0)); // merah transparan

                                    var watermarkSize = gfx.MeasureString(watermarkText, watermarkFont);

                                    gfx.Save();
                                    gfx.TranslateTransform(page.Width / 2, page.Height / 2);
                                    gfx.RotateTransform(
                                        -Math.Atan(page.Height / page.Width) * 180 / Math.PI);
                                    gfx.TranslateTransform(-page.Width / 2, -page.Height / 2);

                                    gfx.DrawString(
                                        watermarkText,
                                        watermarkFont,
                                        watermarkBrush,
                                        new XPoint(
                                            (page.Width - watermarkSize.Width) / 2,
                                            (page.Height - watermarkSize.Height) / 2),
                                        XStringFormats.Default);

                                    gfx.Restore();

                                    // ── Label "COPY X of N" di pojok kanan atas ──
                                    XFont labelFont = new XFont("Arial", 10);
                                    XBrush labelBrush = new XSolidBrush(XColor.FromArgb(255, 200, 0, 0));
                                    XBrush bgBrush = new XSolidBrush(XColor.FromArgb(255, 255, 235, 235));

                                    string labelText = $"COPY {c + 1} of {printCopy}";
                                    var labelSize = gfx.MeasureString(labelText, labelFont);

                                    double padding = 4;
                                    double labelX = page.Width - labelSize.Width - padding * 2 - 10;
                                    double labelY = 8;

                                    // Background label
                                    gfx.DrawRectangle(
                                        bgBrush,
                                        new XRect(labelX - padding, labelY - padding,
                                                  labelSize.Width + padding * 2,
                                                  labelSize.Height + padding * 2));

                                    // Border label
                                    gfx.DrawRectangle(
                                        new XPen(XColor.FromArgb(255, 200, 0, 0), 0.5),
                                        new XRect(labelX - padding, labelY - padding,
                                                  labelSize.Width + padding * 2,
                                                  labelSize.Height + padding * 2));

                                    // Teks label
                                    gfx.DrawString(
                                        labelText,
                                        labelFont,
                                        labelBrush,
                                        new XPoint(labelX, labelY + labelSize.Height),
                                        XStringFormats.Default);
                                }
                            }
                        }

                        outputDoc.Save(multiCopyPath);
                    }

                    finalRelativePath = multiCopyRelative;
                    Services.PreviewFileService.TryDelete(sourcePdfPath);   // the single-copy step, not served
                }

                // a new file name per request, so the browser never serves an older copy from its cache
                return Json(new { status = true, data = finalRelativePath });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        //fungsi tambahan untuk menghapus cache PDF dan watermark ketika dokumen di-approve, agar perubahan terbaru bisa terlihat saat diunduh atau dicetak
        private void DeleteDocumentCache(DocumentMaintenance documentMaintenance, string webRootPath)
        {
            try
            {
                string filePath = documentMaintenance?.FILE_PATH;

                // ✅ FILE_PATH null → ambil dari DB
                if (string.IsNullOrEmpty(filePath))
                {
                    if (documentMaintenance?.DOCUMENT_TRANSACTION_ID == null) return;

                    var docFromDb = documentMaintenanceRepo
                        .Search(new DocumentMaintenance
                        {
                            DOCUMENT_TRANSACTION_ID = documentMaintenance.DOCUMENT_TRANSACTION_ID
                        }, null, db, 1, 1)
                        .FirstOrDefault();

                    filePath = docFromDb?.FILE_PATH;
                }

                if (string.IsNullOrEmpty(filePath)) return;

                string[] split = filePath.Split("/");
                if (split.Length <= 4) return;

                string fileName = split[4];
                string ext = GetFileExtension(fileName);

                // Hapus cache PDF
                string cachedPdf = DMS.Services.UploadPath.Root + "/Upload/ATTACHMENT/DOCUMENT_TEMP/TEMP_"
                    + fileName.Replace("." + ext, ".pdf");

                // under the cache's lock: waits for a build in progress, retries while a view copies it.
                // The stamped copies are per request now (PreviewFileService); the hourly cleanup removes them.
                Services.PreviewFileService.DeleteCache(cachedPdf);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WARN] DeleteDocumentCache error: {ex.Message}");
            }
        }

    }



    
}
