using DMS.Common.Controllers;
using DMS.Common.Models;
using DMS.Hubs;
using DMS.Models;
using DMS.Models.DB;
using DMS.Models.DB.Commons;
using DMS.Models.Repo;
using Hangfire;
using MDC.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using System.Data;
using System.Globalization;
using System.Text;
//Recommit DINA
namespace DMS.Controllers
{
    public class UserDashboardController : BaseController
    {
        DBContext db;
        private IWebHostEnvironment Environment;
        private readonly IBackgroundJobClient backgroundJobClient;
        private EmailService EmailService;
        private IHubContext<NotificationsHub> _hubContext;

        public UserDashboardController(DBContext db, IWebHostEnvironment environment, IBackgroundJobClient backgroundJobClient,
             IHubContext<NotificationsHub> hubContext, IOptions<EmailConfiguration> options)
        {
            this.db = db;
            Environment = environment;
            this.backgroundJobClient = backgroundJobClient;
            EmailService = new EmailService(options, environment);
            _hubContext = hubContext;
        }

        private UserDashboardRepo UserDashboardRepo = UserDashboardRepo.Instance;
        private DocumentMaintenanceRepo documentMaintenanceRepo = DocumentMaintenanceRepo.Instance;
        private DepartmentMasterRepo departmentMasterRepo = DepartmentMasterRepo.Instance;
        private SectionMasterRepo sectionMasterRepo = SectionMasterRepo.Instance;
        private DocumentMasterRepo documentMasterRepo = DocumentMasterRepo.Instance;
        private MSystemRepo mSystemRepo = MSystemRepo.Instance;
        private P4DMaintenanceRepo P4DMaintenanceRepo = P4DMaintenanceRepo.Instance;
        private DocumentLogRepo documentLogRepo = DocumentLogRepo.Instance;
        private DocumentFolderPersonalRepo DocumentFolderPersonalRepo = DocumentFolderPersonalRepo.Instance;

        public IActionResult Index(string DOCUMENT_CODE)
        {
            if (HttpContext.Session.GetString("USERNAME") == null)
            {
                string param = "/UserDashboard/Index?DOCUMENT_CODE=" + DOCUMENT_CODE;
                return RedirectToAction("Login", "Auth", new { param });
            }
            else
            {
                string menuURLList = HttpContext.Session.GetString("menuURL");

                if (!menuURLList.Contains("/UserDashboard/Index"))
                {
                    Response.StatusCode = 403;
                    return View("Error403");
                }
            }

            // add authorization function
            ViewData["Acknowledge"] = HttpContext.Session.GetString("functionList").Contains("USERDASHBOARD-PUBLISH");


            ViewData["Title"] = "My Documents";

            return View();
        }

        /// <summary>
        /// Reference Documents tab (request Hendra 2026-11-18): the documents the login user can
        /// read only through Reference Access (dbo.fn_Document_AccessReason = 5) - view only - with
        /// the date the access ends. Documents the user holds by any other right are in the
        /// normal list, not here.
        /// </summary>
        [HttpGet]
        public JsonResult ReferenceDocuments()
        {
            string username = GetLoginUsername();
            if (username == null) return Json(new { status = false, message = "Session expired. Please log in again." });
            if (!HasMenuAccess("/UserDashboard/Index")) return Json(new { status = false, message = "You are not authorized to use this feature." });

            try
            {
                var rows = new List<object>();
                var connection = Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetDbConnection(db.Database);
                bool wasClosed = connection.State != ConnectionState.Open;
                if (wasClosed) connection.Open();
                try
                {
                    using var command = connection.CreateCommand();
                    command.CommandText = @"
                        SELECT D.DOCUMENT_TRANSACTION_ID, D.DOCUMENT_CODE, D.DOCUMENT_TRANSACTION_NAME, D.REVISION, D.DOCUMENT_DATE,
                               D.FILE_PATH, ISNULL(OD.DEPARTMENT_CODE + ' - ' + OD.DEPARTMENT_NAME, D.DEPARTMENT_NAME) AS OWNER_DEPARTMENT,
                               C.DOCUMENT_CODE AS CATEGORY_CODE, C.DOCUMENT_NAME AS CATEGORY_NAME, G.VALID_TO
                        FROM dbo.TB_R_DOCUMENT D
                        LEFT JOIN dbo.TB_M_DOCUMENT C ON C.DOCUMENT_ID = D.DOCUMENT_ID
                        LEFT JOIN dbo.TB_M_DEPARTMENT OD ON OD.DEPARTMENT_ID = D.DEPARTMENT
                        CROSS APPLY (SELECT MAX(RA.VALID_TO) AS VALID_TO
                                     FROM dbo.TB_M_REFERENCE_ACCESS RA
                                     WHERE RA.VIEWER_USERNAME = @U AND RA.OWNER_DEPARTMENT_ID = D.DEPARTMENT AND RA.[STATUS] = 1
                                       AND (RA.DOCUMENT_ID IS NULL OR RA.DOCUMENT_ID = D.DOCUMENT_ID)
                                       AND CAST(GETDATE() AS DATE) BETWEEN RA.VALID_FROM AND RA.VALID_TO) G
                        WHERE G.VALID_TO IS NOT NULL
                          AND dbo.fn_Document_AccessReason(@U, D.DOCUMENT_TRANSACTION_ID) = 5
                        ORDER BY D.DOCUMENT_CODE";
                    var p = command.CreateParameter();
                    p.ParameterName = "@U";
                    p.Value = username;
                    command.Parameters.Add(p);

                    using var r = command.ExecuteReader();
                    while (r.Read())
                    {
                        rows.Add(new
                        {
                            id = Convert.ToInt32(r["DOCUMENT_TRANSACTION_ID"]),
                            code = r["DOCUMENT_CODE"] as string,
                            title = r["DOCUMENT_TRANSACTION_NAME"] as string,
                            revision = r["REVISION"] == DBNull.Value ? null : r["REVISION"].ToString(),
                            date = r["DOCUMENT_DATE"] == DBNull.Value ? (DateTime?)null : Convert.ToDateTime(r["DOCUMENT_DATE"]),
                            filePath = r["FILE_PATH"] as string,
                            owner = r["OWNER_DEPARTMENT"] as string,
                            category = r["CATEGORY_NAME"] as string,
                            categoryCode = r["CATEGORY_CODE"] as string,
                            validTo = Convert.ToDateTime(r["VALID_TO"]).ToString("yyyy-MM-dd")
                        });
                    }
                }
                finally
                {
                    if (wasClosed) connection.Close();
                }
                return Json(new { status = true, data = rows });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetByKey(DocumentControlMaintenance data)
        {
            try
            {
                DocumentControlMaintenance result = UserDashboardRepo.GetByKey(data, db);
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public ActionResult Search(DocumentControlMaintenance data, bool initialMode)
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
                    var listData = UserDashboardRepo.Search(data, GetLoginUsername(), db, pageNumber, pageSize);
                    var dataCount = UserDashboardRepo.Search(data, GetLoginUsername(), db, null, null).Count;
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
                    list.Add(new Select2() { text = data.DEPARTMENT_NAME, id = data.DEPARTMENT_CODE });
                }
                return Json(new { status = true, items = list });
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



        public JsonResult GetDataByDocumentNo(DocumentMaintenance data)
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

        [HttpPost]
        public JsonResult AcknowledgeDocument(DocumentLog data, PublishHistory history)
        {
            JsonResult denied = DenyWithoutFunction("USERDASHBOARD-PUBLISH");
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;

            try
            {
                // The department comes from the login user, not from the browser: the row
                // only carries the creator department (bug 2026-11-10).
                if (history?.DOCUMENT_CTRL_ID == null)
                {
                    return Json(new { status = false, message = "Document is not found." });
                }

                result = UserDashboardRepo.Acknowledge(history.DOCUMENT_CTRL_ID.Value, GetLoginUsername(), db);
                if (result.status)
                {
                    data.LOG_TYPE = "4";
                    documentLogRepo.Insert(data, GetLoginUsername(), db);
                }
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDepartmentByDivision(string q, string pageLimit, string page, string param)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentMaintenance oSystem = new DocumentMaintenance();
                if (q != "")
                    oSystem.DIVISION = '*' + q + '*';
                if (param != "")
                    oSystem.DIVISION = param;

                int result, pageInt;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 1;
                }

                IList<DocumentMaintenance> dataList = (IList<DocumentMaintenance>)documentMaintenanceRepo.SearchDepartmentByDivision(oSystem, db, pageInt, int.Parse(pageLimit));
                //.GroupBy(x => x.SYSTEM_VALUE).Select(x => x.First()).ToList();

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.DEPARTMENT_NAME, id = data.DEPARTMENT_CODE });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }
        public JsonResult GetUserDocumentNo(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentControlMaintenance oDocumentMaster = new DocumentControlMaintenance();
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

                IList<UserDashboardDocument> dataList = UserDashboardRepo.Search(oDocumentMaster, GetLoginUsername(), db, pageInt, int.Parse(pageLimit))
                    .GroupBy(x => x.DOCUMENT_CODE).Select(x => x.First()).ToList();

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

        public JsonResult GetUserDocumentName(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentControlMaintenance oDocumentMaster = new DocumentControlMaintenance();
                if (q != null)
                    oDocumentMaster.DOCUMENT_NAME = '*' + q + '*';

                int result, pageInt;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 1;
                }

                IList<UserDashboardDocument> dataList = UserDashboardRepo.Search(oDocumentMaster, GetLoginUsername(), db, pageInt, int.Parse(pageLimit))
                    .GroupBy(x => x.DOCUMENT_CODE).Select(x => x.First()).ToList();

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.DOCUMENT_NAME, id = data.DOCUMENT_NAME });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }


        // ---------- Personal folder tree (request Hendra 2026-08-29: "My Document
        // itu punya dashboard user" - fully separate per user from Document
        // Control's global folder tree, own tables/SPs, see
        // TB_M_DOCUMENT_FOLDER_PERSONAL / TB_R_DOCUMENT_FOLDER_PERSONAL). Every
        // action is scoped to GetLoginUsername() - a user only ever sees/touches
        // their own folders. ----------

        public JsonResult GetFolderTree()
        {
            try
            {
                IList<DocumentFolderPersonal> result = DocumentFolderPersonalRepo.GetTree(GetLoginUsername(), db);
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult CreateFolder(string folderName, int? parentId)
        {
            JsonResult denied = DenyWithoutLogin();
            if (denied != null)
            {
                return denied;
            }

            try
            {
                DBResult result = DocumentFolderPersonalRepo.Insert(new DocumentFolderPersonal { FOLDER_NAME = folderName, PARENT_ID = parentId }, GetLoginUsername(), db);
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult RenameFolder(int folderId, string folderName)
        {
            JsonResult denied = DenyWithoutLogin();
            if (denied != null)
            {
                return denied;
            }

            try
            {
                string username = GetLoginUsername();
                DocumentFolderPersonal existing = DocumentFolderPersonalRepo.GetTree(username, db).FirstOrDefault(f => f.FOLDER_ID == folderId);
                if (existing == null)
                {
                    return Json(new { status = false, message = "Folder not found" });
                }

                DBResult result = DocumentFolderPersonalRepo.Update(new DocumentFolderPersonal { FOLDER_ID = folderId, FOLDER_NAME = folderName, PARENT_ID = existing.PARENT_ID }, username, db);
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult DeleteFolder(int folderId)
        {
            JsonResult denied = DenyWithoutLogin();
            if (denied != null)
            {
                return denied;
            }

            try
            {
                DBResult result = DocumentFolderPersonalRepo.Delete(new DocumentFolderPersonal { FOLDER_ID = folderId }, GetLoginUsername(), db);
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult MoveDocumentsToFolder(List<int> documentTransactionIds, int? folderId)
        {
            JsonResult denied = DenyWithoutLogin();
            if (denied != null)
            {
                return denied;
            }

            try
            {
                string username = GetLoginUsername();
                foreach (var id in documentTransactionIds)
                {
                    DBResult result = UserDashboardRepo.AssignFolder(id, folderId, username, db);
                    if (!result.status)
                    {
                        return Json(result);
                    }
                }

                return Json(new { status = true, message = "Document(s) moved successfully" });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public IActionResult DownloadDocument(string path)
        {
            IActionResult fileDenied = FileAccessDenied(db, path);
            if (fileDenied != null) return fileDenied;

            string webRootPath = Environment.WebRootPath;
            // Hanya file di wwwroot/Upload/ATTACHMENT/ (perbaikan path traversal 2026-11-06)
            string fullPath = Services.UploadPath.Resolve(webRootPath, path);
            if (fullPath == null || !System.IO.File.Exists(fullPath)) return NotFound();
            string fileName = Path.GetFileName(fullPath);

            // Source file only for the creator and Document Control (2026-11-10); others get the
            // uncontrolled PDF from DocumentMaintenance/DownloadAttachment.
            int? ownerDocumentId = Services.DocumentAccessService.FindDocumentByFile(db, path);
            if (path.Contains("/DOCUMENT_TRANSACTION/", StringComparison.OrdinalIgnoreCase)
                && !Services.DocumentAccessService.CanDownloadSource(db, GetLoginUsername(), ownerDocumentId))
            {
                return RedirectToAction("DownloadAttachment", "DocumentMaintenance", new { FILE_PATH = path, DOCUMENT_TRANSACTION_ID = ownerDocumentId });
            }

            byte[] bytes = System.IO.File.ReadAllBytes(fullPath);

            // Audit trail akses (2026-11-06)
            Services.DocumentAccessLogService.Log(db, HttpContext, Services.DocumentAccessLogService.Download, filePath: path);

            return File(bytes, "application/force-download", fileName);
        }

        //Export grid dokumen di UserDashboard ke Excel - kolom mengikuti grid di halaman
        //(pola sama seperti DocumentMasterlistController.DownloadExcel), scope data sama
        //seperti grid (Search discoped ke login user lewat UserDashboardRepo.Search).
        public IActionResult DownloadExcel()
        {
            IList<UserDashboardDocument> listData = UserDashboardRepo.Search(
                new DocumentControlMaintenance(), GetLoginUsername(), db, null, null);

            IWorkbook workbook = new XSSFWorkbook();
            ISheet sheet = workbook.CreateSheet("Document Request");

            string[] headers = {
                "No", "Document No", "Document Name", "Category", "Status", "Accepted", "Revision",
                "Division", "Department", "Classified", "Date", "Next Review", "Item Changed", "Reason",
                "Created By", "Created Date", "Changed By", "Changed Date"
            };

            IRow headerRow = sheet.CreateRow(0);
            for (int col = 0; col < headers.Length; col++)
            {
                headerRow.CreateCell(col).SetCellValue(headers[col]);
            }

            int rowIndex = 1;
            int no = 1;
            foreach (UserDashboardDocument item in listData)
            {
                IRow row = sheet.CreateRow(rowIndex);
                row.CreateCell(0).SetCellValue(no);
                row.CreateCell(1).SetCellValue(item.DOCUMENT_CODE);
                row.CreateCell(2).SetCellValue(item.DOCUMENT_NAME);
                row.CreateCell(3).SetCellValue(item.CATEGORY_CODE);
                row.CreateCell(4).SetCellValue(item.DOC_STATUS_VAL);
                row.CreateCell(5).SetCellValue(item.PUBLISH_FLAG == 1 ? "YES" : "NO");
                row.CreateCell(6).SetCellValue(item.REVISION ?? 0);
                row.CreateCell(7).SetCellValue(item.DIVISION + " - " + item.DIVISION_NAME);
                row.CreateCell(8).SetCellValue(item.DEPARTMENT_CODE + " - " + item.DEPARTMENT_NAME);
                row.CreateCell(9).SetCellValue(item.CLASSIFIED_VAL);
                row.CreateCell(10).SetCellValue(item.DOCUMENT_DATE?.ToString("dd-MM-yyyy") ?? "");
                row.CreateCell(11).SetCellValue(item.NEXT_REVIEW_DATE?.ToString("dd-MM-yyyy") ?? "");
                row.CreateCell(12).SetCellValue(item.ITEM_CHANGED);
                row.CreateCell(13).SetCellValue(item.REASON);
                row.CreateCell(14).SetCellValue(item.CREATED_BY);
                row.CreateCell(15).SetCellValue(item.CREATED_DT?.ToString("dd-MM-yyyy HH:mm:ss") ?? "");
                row.CreateCell(16).SetCellValue(item.CHANGED_BY);
                row.CreateCell(17).SetCellValue(item.CHANGED_DT?.ToString("dd-MM-yyyy HH:mm:ss") ?? "");

                rowIndex++;
                no++;
            }

            for (int col = 0; col < headers.Length; col++)
            {
                sheet.AutoSizeColumn(col);
            }

            byte[] fileBytes;
            using (var memoryStream = new MemoryStream())
            {
                workbook.Write(memoryStream);
                fileBytes = memoryStream.ToArray();
            }

            return File(fileBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "DOCUMENT-REQUEST-" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".xlsx");
        }
    }
}
