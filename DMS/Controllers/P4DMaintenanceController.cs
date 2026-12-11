using DMS.Common.Controllers;
using DMS.Common.Models;
using DMS.Hubs;
using DMS.Models;
using DMS.Models.DB;
using DMS.Models.DB.Commons;
using DMS.Models.Repo;
using DMS.Services;
using Hangfire;
using MDC.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NPOI.POIFS.Crypt.Dsig;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using System.Data;
using System.Globalization;
using System.Text;
//Recommit DINA
namespace DMS.Controllers
{
    public class P4DMaintenanceController : BaseController
    {
        DBContext db;
        private IWebHostEnvironment Environment;
        private readonly IBackgroundJobClient backgroundJobClient;
        private EmailService EmailService;
        private IHubContext<NotificationsHub> _hubContext;

        public P4DMaintenanceController(DBContext db, IWebHostEnvironment environment, IBackgroundJobClient backgroundJobClient,
             IHubContext<NotificationsHub> hubContext, IOptions<EmailConfiguration> options)
        {
            this.db = db;
            Environment = environment;
            this.backgroundJobClient = backgroundJobClient;
            EmailService = new EmailService(options, environment);
            _hubContext = hubContext;
        }

        private P4DMaintenanceRepo P4DMaintenanceRepo = P4DMaintenanceRepo.Instance;
        private DocumentMaintenanceRepo documentMaintenanceRepo = DocumentMaintenanceRepo.Instance;
        private DepartmentMasterRepo departmentMasterRepo = DepartmentMasterRepo.Instance;
        private SectionMasterRepo sectionMasterRepo = SectionMasterRepo.Instance;
        private DocumentMasterRepo documentMasterRepo = DocumentMasterRepo.Instance;
        private MSystemRepo mSystemRepo = MSystemRepo.Instance;

        public IActionResult Index(string DOCUMENT_CODE)
        {
            if (HttpContext.Session.GetString("USERNAME") == null)
            {
                string param = "/P4DMaintenance/Index?DOCUMENT_CODE=" + DOCUMENT_CODE;
                return RedirectToAction("Login", "Auth", new { param });
            }
            else
            {
                string menuURLList = HttpContext.Session.GetString("menuURL");

                if (!menuURLList.Contains("/P4DMaintenance/Index"))
                {
                    Response.StatusCode = 403;
                    return View("Error403");
                }
            }

            // add authorization function
            ViewData["Add"] = HttpContext.Session.GetString("functionList").Contains("P4D-ADD");
            ViewData["Edit"] = HttpContext.Session.GetString("functionList").Contains("P4D-EDIT");
            ViewData["Delete"] = HttpContext.Session.GetString("functionList").Contains("P4D-DELETE");
            ViewData["Download"] = HttpContext.Session.GetString("functionList").Contains("P4D-DOWNLOAD");
            ViewData["Distribution"] = HttpContext.Session.GetString("functionList").Contains("P4D-DISTRIBUTION");
            ViewData["Receive"] = HttpContext.Session.GetString("functionList").Contains("P4D-RECEIVE");
            ViewData["UnReceive"] = HttpContext.Session.GetString("functionList").Contains("P4D-UNRECEIVE");
            ViewData["Reject"] = HttpContext.Session.GetString("functionList").Contains("P4D-REJECT");
            ViewData["Send"] = HttpContext.Session.GetString("functionList").Contains("P4D-SEND");
            ViewData["DocumentControlAccess"] = GetDocumentAccessControl();
            ViewData["StampLayout"] = GetDocumentAccessControl() == true
                && HttpContext.Session.GetString("functionList").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(StampFunctionId);

            bool? isaccess = GetDocumentAccessControl();


            ViewData["Title"] = "Document Registration";

            return View();
        }

        public JsonResult GetByKey(DocumentControlMaintenance data)
        {
            try
            {
                DocumentControlMaintenance result = P4DMaintenanceRepo.Search(data, null, db, 1, 1).FirstOrDefault();
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // Rincian per-department untuk side panel "Acceptance Detail" (klik kolom
        // Acceptance) - sama persis dengan DocumentControlDashboardController versi
        // (request Hendra 2026-08-15, samakan format popup-nya).
        public JsonResult SearchDistributionDetail(int documentTransactionId)
        {
            try
            {
                IList<DocumentDistribution> dataList = P4DMaintenanceRepo.SearchDocumentDistribution(
                    new DocumentDistribution { DOCUMENT_TRANSACTION_ID = documentTransactionId }, db, null, null);

                return Json(new { status = true, data = dataList });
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
                    data.OPERATION_TYPE = 1;

                    var listData = P4DMaintenanceRepo.Search(data, GetLoginUsername(), db, pageNumber, pageSize);
                    var dataCount = P4DMaintenanceRepo.Search(data, GetLoginUsername(), db, null, null).Count;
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
                    list.Add(new Select2() { text = data.DEPARTMENT_CODE, id = data.DEPARTMENT_CODE });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetControlDocumentNo(string q, string pageLimit, string page)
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

                IList<DocumentControlMaintenance> dataList = P4DMaintenanceRepo.Search(oDocumentMaster, null, db, pageInt, int.Parse(pageLimit))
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

        public JsonResult GetControlDocumentNoLoginBased(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentControlMaintenance oDocumentMaster = new DocumentControlMaintenance();
                oDocumentMaster.DEPARTMENT_ID = GetLoginDepartmentId();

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

                IList<DocumentControlMaintenance> dataList = P4DMaintenanceRepo.Search(oDocumentMaster, null, db, pageInt, int.Parse(pageLimit))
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

        public JsonResult GetControlDocumentName(string q, string pageLimit, string page)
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

                IList<DocumentControlMaintenance> dataList = P4DMaintenanceRepo.Search(oDocumentMaster, null, db, pageInt, int.Parse(pageLimit))
                    .GroupBy(x => x.DOCUMENT_NAME).Select(x => x.First()).ToList();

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

        public JsonResult GetControlDocumentNameLoginBased(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentControlMaintenance oDocumentMaster = new DocumentControlMaintenance();
                oDocumentMaster.DEPARTMENT_ID = GetLoginDepartmentId();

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

                IList<DocumentControlMaintenance> dataList = P4DMaintenanceRepo.Search(oDocumentMaster, null, db, pageInt, int.Parse(pageLimit))
                    .GroupBy(x => x.DOCUMENT_NAME).Select(x => x.First()).ToList();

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

        public JsonResult GetDataByDocumentNo(DocumentMaintenance data)
        {
            try
            {
                DocumentMaintenance result = documentMaintenanceRepo.Search(data, null, db, 1, 1).FirstOrDefault();
                // the management system, for the document summary in Register Document (2026-11-26)
                string system = result == null ? null : MgmtSystemService.CategorySystem(db, result.DOCUMENT_ID);
                return Json(new { status = true, data = result, system });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public async Task<JsonResult> AddEditAsync(string screenMode, DocumentControlMaintenance data)
        {
            JsonResult denied = screenMode == "ADD" ? DenyP4D("P4D-ADD", false) : DenyP4DFor("P4D-EDIT", data.DOCUMENT_CTRL_ID);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;
            //string folderName = "/Upload/";
            //string webRootPath = Environment.WebRootPath;

            try
            {
                //if (Request.Form.Files.Count > 0)
                //{
                //    IFormFile file = Request.Form.Files[0];
                //    MSystem mSystem = mSystemRepo.GetByKey(new MSystem { SYSTEM_TYPE = "UPLOAD_FOLDER", SYSTEM_CODE = "DOCUMENT_MASTER" }, db);

                //    string extension = Path.GetExtension(file.FileName);
                //    string path = folderName + mSystem.SYSTEM_VALUE.Trim();
                //    string pathSave = webRootPath + folderName + mSystem.SYSTEM_VALUE.Trim();
                //    string documentname = data.DOCUMENT_NAME;
                //    documentname = documentname.Replace(" ", "_");
                //    string fileName = documentname + extension;
                //    string finalPath = pathSave + fileName;


                //    if (!Directory.Exists(pathSave))
                //    {
                //        Directory.CreateDirectory(pathSave);
                //    }

                //    if (data.FILE_PATH != null)
                //    {
                //        string pathCheck = webRootPath + data.FILE_PATH.Trim();
                //        //Delete File
                //        if (System.IO.File.Exists(pathCheck))
                //        {
                //            System.IO.File.Delete(pathCheck);
                //        }
                //    }

                //    data.FILE_PATH = path + fileName;
                //    //Save File to Local Storage
                //    using (var stream = new FileStream(finalPath, FileMode.Create))
                //    {
                //        file.CopyTo(stream);
                //    }
                //}

                if (screenMode == "ADD")
                {
                    result = P4DMaintenanceRepo.Insert(data, GetLoginUsername(), db);
                    if (result.returnId != 0)
                    {
                        backgroundJobClient.Enqueue(() => SendApprovalEmailAsync(result.returnId, GetLoginUsername(),
                             this.Request.Scheme, this.Request.Host.ToString(), this.Request.PathBase.ToString()));
                    }
                }
                else
                {
                    result = P4DMaintenanceRepo.Update(data, GetLoginUsername(), db);
                }
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public void SendApprovalEmailAsync(int documentCtrlId, string loginUsername, string scheme, string hostString, string pathBase)
        {
            DocumentControlMaintenance documentControlMaintenance = P4DMaintenanceRepo.Search(new DocumentControlMaintenance { DOCUMENT_CTRL_ID = documentCtrlId }, loginUsername, db, 1, 1).FirstOrDefault();

            if (documentControlMaintenance != null)
            {
                // Management System (2026-11-19): the Document Control of the document's system (QA for QMS, SHE for K3L)
                List<User> recipients = Services.NotificationRecipientService.ForDocumentControl(db, documentControlMaintenance.DOCUMENT_TRANSACTION_ID);
                if (recipients.Count > 0)
                {
                    string dateString = documentControlMaintenance.DOCUMENT_DATE?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "-";

                    User creator = UserRepo.Instance.GetByKey(new User { USERNAME = documentControlMaintenance.CREATED_BY }, db);

                    IList<MSystem> emailTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "P4D_APPROVAL_REQUEST_EMAIL_TEMPLATE" }, db, null, null);
                    string subject = emailTemplate.Where(x => x.SYSTEM_CODE == "SUBJECT").First().SYSTEM_VALUE
                         .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE);
                    string title = emailTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE;
                    string body = emailTemplate.Where(x => x.SYSTEM_CODE == "BODY").First().SYSTEM_VALUE
                        .Replace("{DOCUMENT_CODE}", EncodeHtml(documentControlMaintenance.DOCUMENT_CODE))
                        .Replace("{DOCUMENT_NAME}", EncodeHtml(documentControlMaintenance.DOCUMENT_NAME))
                        .Replace("{DOCUMENT_DATE}", dateString)
                        .Replace("{REVISION}", documentControlMaintenance.REVISION.ToString())
                        .Replace("{CREATOR}", EncodeHtml(creator?.FULL_NAME ?? documentControlMaintenance.CREATED_BY))
                        .Replace("{DOCUMENT_TYPE}", EncodeHtml(GetDocumentTypeText(documentControlMaintenance.DOCUMENT_TYPE)))
                        .Replace("{CLASSIFICATION}", EncodeHtml(string.IsNullOrEmpty(documentControlMaintenance.CLASSIFIED_VAL)
                            ? "-" : documentControlMaintenance.CLASSIFIED + " - " + documentControlMaintenance.CLASSIFIED_VAL))
                        .Replace("{DIVISION}", EncodeHtml(documentControlMaintenance.DIVISION + " - " + documentControlMaintenance.DIVISION_NAME))
                        .Replace("{DEPARTMENT}", EncodeHtml(documentControlMaintenance.DEPARTMENT_CODE + " - " + documentControlMaintenance.DEPARTMENT_NAME));
                    string buttonLink = $"{scheme}://{hostString}{pathBase}" + emailTemplate.Where(x => x.SYSTEM_CODE == "BUTTON_LINK").First().SYSTEM_VALUE
                        .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE);

                    if (NotificationSettingRepo.Instance.IsEmailEnabled("P4D_APPROVAL_REQUEST", db))
                        EnqueueEmails(recipients, subject, title, body, buttonLink);

                    IList<MSystem> notificationTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "P4D_APPROVAL_REQUEST_NOTIFICATION" }, db, null, null);

                    foreach (string toUsername in recipients.Select(x => x.USERNAME))
                    {
                        Notification notification = new Notification
                        {
                            NOTIFICATION_TEXT = notificationTemplate.Where(x => x.SYSTEM_CODE == "TEXT").First().SYSTEM_VALUE
                            .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE),
                            NOTIFICATION_TITLE = notificationTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE
                            .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE),
                            NOTIFICATION_URL = notificationTemplate.Where(x => x.SYSTEM_CODE == "URL").First().SYSTEM_VALUE
                            .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE),
                            USERNAME = toUsername,
                        };

                        DBResult result = NotificationRepo.Instance.Insert(notification, loginUsername, db);
                        if (result.status)
                        {
                            _hubContext.Clients.Group(toUsername).SendAsync("ReceiveMessage", "New document approval request, check notification!");
                        }
                    }
                }
            }
        }

        // Email progres registrasi P4D ke pendaftar (request Hendra 2026-11-05), satu
        // email per tahap QAD: "receive" (Draft -> Checking), "reject", "distributed"
        // (Send Distribution All). Accept sengaja tidak kirim email - biasanya langsung
        // disusul distribusi oleh QAD, jadi cukup email "distributed".
        // Penerima: pendaftar P4D (TB_R_CTRL_DOCUMENT.CREATED_BY) + penginput dokumen
        // sumbernya (TB_R_DOCUMENT.CREATED_BY) kalau orangnya beda.
        public void SendP4DStatusEmail(int documentCtrlId, string loginUsername, string mode, string scheme, string hostString, string pathBase, string remark)
        {
            DocumentControlMaintenance p4d = P4DMaintenanceRepo.Search(new DocumentControlMaintenance { DOCUMENT_CTRL_ID = documentCtrlId }, null, db, 1, 1).FirstOrDefault();
            if (p4d == null)
            {
                return;
            }

            // the markups QMS made on the document go with the reason (2026-12-10)
            if (mode == "reject")
            {
                int marks = MarkupCount(documentCtrlId, out int pages);
                if (marks > 0)
                    remark = (string.IsNullOrWhiteSpace(remark) ? "" : remark.Trim() + " ") + $"({marks} markup{(marks == 1 ? "" : "s")} on {pages} page{(pages == 1 ? "" : "s")} - open the document in DCS to see them)";
            }

            DocumentMaintenance sourceDocument = p4d.DOCUMENT_TRANSACTION_ID == null ? null : documentMaintenanceRepo
                .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = p4d.DOCUMENT_TRANSACTION_ID }, null, db, 1, 1).FirstOrDefault();

            User actor = UserRepo.Instance.GetByKey(new User { USERNAME = loginUsername }, db);
            string actorName = actor?.FULL_NAME ?? loginUsername;
            User registrant = UserRepo.Instance.GetByKey(new User { USERNAME = p4d.CREATED_BY }, db);

            string heading, message, statusText, statusColor, subjectStatus, judgement, actionLabel, nextStep;
            if (mode == "reject")
            {
                heading = "Registration Rejected";
                message = "Your document registration has been <strong>rejected by " + EncodeHtml(actorName) + "</strong> (Document Control). Please review the remark below, revise the document if needed and register it again.";
                statusText = "Rejected";
                statusColor = "#B91C1C";
                subjectStatus = "Document Registration Rejected";
                judgement = "DITOLAK oleh " + actorName;
                actionLabel = "Rejected By";
                nextStep = "-";
            }
            else if (mode == "distributed")
            {
                heading = "Document Distributed";
                message = "Your document registration is <strong>complete</strong>. The document has been distributed by " + EncodeHtml(actorName) + " (Document Control) to the target departments.";
                statusText = "Distributed";
                statusColor = "#15803D";
                subjectStatus = "Document Distributed";
                judgement = "DIDISTRIBUSIKAN oleh " + actorName;
                actionLabel = "Distributed By";
                nextStep = "Acknowledgment by the receiving departments";
            }
            else
            {
                heading = "Registration Received";
                message = "Your document registration has been <strong>received by " + EncodeHtml(actorName) + "</strong> (Document Control) and is now being checked.";
                statusText = "Checking";
                statusColor = "#C2410C";
                subjectStatus = "Document Registration Received";
                judgement = "DITERIMA oleh " + actorName + " dan sedang diperiksa";
                actionLabel = "Received By";
                nextStep = "Accept & distribution by Document Control";
            }

            string dateString = p4d.DOCUMENT_DATE?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) ?? "-";
            string classification = string.IsNullOrEmpty(p4d.CLASSIFIED_VAL) ? "-" : p4d.CLASSIFIED + " - " + p4d.CLASSIFIED_VAL;
            string flowHtml = BuildP4DFlowHtml(mode, registrant?.FULL_NAME ?? p4d.CREATED_BY, p4d.CREATED_DT, actorName);

            List<User> recipients = Services.NotificationRecipientService.ForUsernames(db, p4d.CREATED_BY, sourceDocument?.CREATED_BY);

            IList<MSystem> emailTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "P4D_APPROVE_REJECT_EMAIL_TEMPLATE" }, db, null, null);
            IList<MSystem> notificationTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "P4D_APPROVE_REJECT_NOTIFICATION" }, db, null, null);
            bool emailEnabled = NotificationSettingRepo.Instance.IsEmailEnabled("P4D_APPROVE_REJECT", db);

            string subject = emailTemplate.Where(x => x.SYSTEM_CODE == "SUBJECT").First().SYSTEM_VALUE
                .Replace("{SUBJECT_STATUS}", subjectStatus)
                .Replace("{DOCUMENT_CODE}", p4d.DOCUMENT_CODE);
            string title = emailTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE;
            string buttonLink = $"{scheme}://{hostString}{pathBase}" + emailTemplate.Where(x => x.SYSTEM_CODE == "BUTTON_LINK").First().SYSTEM_VALUE
                .Replace("{DOCUMENT_CODE}", p4d.DOCUMENT_CODE);

            foreach (User user in recipients)
            {
                if (emailEnabled && user.CAN_EMAIL)
                {
                    List<string> toAddresses = new List<string> { user.EMAIL };
                    string body = emailTemplate.Where(x => x.SYSTEM_CODE == "BODY").First().SYSTEM_VALUE
                        .Replace("{HEADING}", heading)
                        .Replace("{MESSAGE}", message)
                        .Replace("{FULL_NAME}", EncodeHtml(user.FULL_NAME))
                        .Replace("{DOCUMENT_CODE}", EncodeHtml(p4d.DOCUMENT_CODE))
                        .Replace("{DOCUMENT_NAME}", EncodeHtml(p4d.DOCUMENT_NAME))
                        .Replace("{DOCUMENT_TYPE}", EncodeHtml(GetDocumentTypeText(p4d.DOCUMENT_TYPE)))
                        .Replace("{CLASSIFICATION}", EncodeHtml(classification))
                        .Replace("{DEPARTMENT}", EncodeHtml(p4d.DEPARTMENT_CODE + " - " + p4d.DEPARTMENT_NAME))
                        .Replace("{REVISION}", p4d.REVISION.ToString())
                        .Replace("{DOCUMENT_DATE}", dateString)
                        .Replace("{ACTION_LABEL}", actionLabel)
                        .Replace("{ACTION_BY}", EncodeHtml(actorName))
                        .Replace("{NEXT_STEP}", EncodeHtml(nextStep))
                        .Replace("{REMARK}", string.IsNullOrWhiteSpace(remark) ? "-" : EncodeHtml(remark))
                        .Replace("{STATUS}", statusText)
                        .Replace("{STATUS_COLOR}", statusColor)
                        .Replace("{P4D_FLOW}", flowHtml);

                    backgroundJobClient.Enqueue(() => EmailService.SendEmailAsync(toAddresses, subject, title, body, buttonLink));
                }

                string notificationText = notificationTemplate.Where(x => x.SYSTEM_CODE == "TEXT").First().SYSTEM_VALUE
                    .Replace("{DOCUMENT_CODE}", p4d.DOCUMENT_CODE)
                    .Replace("{JUDGEMENT}", judgement);
                if (mode == "reject")
                {
                    notificationText = WithRejectReason(notificationText, remark);
                }

                Notification notification = new Notification
                {
                    NOTIFICATION_TEXT = notificationText,
                    NOTIFICATION_TITLE = notificationTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE
                    .Replace("{DOCUMENT_CODE}", p4d.DOCUMENT_CODE),
                    NOTIFICATION_URL = notificationTemplate.Where(x => x.SYSTEM_CODE == "URL").First().SYSTEM_VALUE
                    .Replace("{DOCUMENT_CODE}", p4d.DOCUMENT_CODE),
                    USERNAME = user.USERNAME,
                };

                DBResult result = NotificationRepo.Instance.Insert(notification, loginUsername, db);
                if (result.status)
                {
                    _hubContext.Clients.Group(user.USERNAME).SendAsync("ReceiveMessage", "Document registration update, check notification!");
                }
            }
        }

        // Tahapan registrasi P4D untuk placeholder {P4D_FLOW}: Registered -> Checking
        // (Receive) -> Accepted -> Distributed. Tanggal per tahap tidak disimpan di
        // TB_R_CTRL_DOCUMENT, jadi hanya tahap Registered yang bertanggal.
        private static string BuildP4DFlowHtml(string mode, string registrantName, DateTime? registeredDate, string actorName)
        {
            // state: done / current / rejected / pending / skipped
            bool rejected = mode == "reject";
            bool distributed = mode == "distributed";
            var steps = new List<(string Label, string Who, string State)>
            {
                ("Registered", registrantName, "done"),
                ("Received & Checked", distributed ? "Document Control" : actorName, rejected ? "rejected" : "done"),
                ("Accepted", "Document Control", distributed ? "done" : rejected ? "skipped" : "current"),
                ("Distributed", distributed ? actorName : "Document Control", distributed ? "done" : rejected ? "skipped" : "pending"),
            };

            StringBuilder html = new StringBuilder();
            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                string icon, color, status;
                switch (step.State)
                {
                    case "done": icon = "&#10003;"; color = "#15803D"; status = "Done"; break;
                    case "rejected": icon = "&#10007;"; color = "#B91C1C"; status = "Rejected"; break;
                    case "current": icon = "&#9679;"; color = "#C2410C"; status = "In Progress"; break;
                    case "skipped": icon = "&#9675;"; color = "#9CA3AF"; status = "Not Processed"; break;
                    default: icon = "&#9675;"; color = "#9CA3AF"; status = "Pending"; break;
                }
                string date = i == 0 ? registeredDate?.ToString("dd MMM yyyy, HH:mm", CultureInfo.InvariantCulture) : null;
                string border = i < steps.Count - 1 ? "border-bottom:1px solid #E3E7ED;" : "";

                html.Append("<tr>")
                    .Append($"<td width=\"24\" valign=\"top\" style=\"padding:10px 0;{border}font-size:14px;line-height:20px;color:{color}\">{icon}</td>")
                    .Append($"<td valign=\"top\" style=\"padding:10px 8px 10px 0;{border}\"><div style=\"font-size:11px;line-height:14px;color:#6B7280\">Step {i + 1} &middot; {System.Net.WebUtility.HtmlEncode(step.Label)}</div>")
                    .Append($"<div style=\"font-size:14px;line-height:20px;font-weight:600;color:#1F2A37\">{System.Net.WebUtility.HtmlEncode(step.Who ?? "-")}</div></td>")
                    .Append($"<td align=\"right\" valign=\"top\" style=\"padding:10px 0;{border}white-space:nowrap\"><div style=\"font-size:12px;line-height:16px;font-weight:600;color:{color}\">{status}</div>")
                    .Append(date != null ? $"<div style=\"font-size:11px;line-height:16px;color:#6B7280\">{date}</div>" : "")
                    .Append("</td></tr>");
            }

            return "<table width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" border=\"0\" role=\"presentation\" style=\"border-collapse:separate;border:1px solid #E3E7ED;border-radius:10px;margin-top:16px\">"
                + "<tr><td style=\"padding:16px 16px 6px 16px\"><div style=\"font-size:12px;line-height:16px;font-weight:600;letter-spacing:0.3px;color:#4B5563;padding-bottom:4px\">REGISTRATION PROGRESS</div>"
                + "<table width=\"100%\" cellspacing=\"0\" cellpadding=\"0\" border=\"0\" role=\"presentation\" style=\"border-collapse:collapse\">"
                + html
                + "</table></td></tr></table>";
        }

        private string GetDocumentTypeText(string documentType)
        {
            if (string.IsNullOrEmpty(documentType)) return "-";
            MSystem system = MSystemRepo.Instance.GetByKey(new MSystem { SYSTEM_TYPE = "DOCUMENT_TYPE", SYSTEM_CODE = documentType }, db);
            return system != null ? documentType + " - " + system.SYSTEM_VALUE : documentType;
        }

        private static string EncodeHtml(string value) => System.Net.WebUtility.HtmlEncode(value ?? "-");

        // TB_R_NOTIFICATION.NOTIFICATION_TEXT holds 255 characters: the reason is shortened to fit
        // (the whole reason stays on the Document Registration grid). The text is shown as HTML.
        private const int NotificationTextMax = 255;
        private static string WithRejectReason(string text, string remark)
        {
            string reason = Services.TemplateMarkerService.CleanText(remark);
            if (string.IsNullOrEmpty(reason)) return text;

            string Build(string r, bool cut) => text + "<br>Alasan: " + System.Net.WebUtility.HtmlEncode(r) + (cut ? "..." : "");
            if (Build(reason, false).Length <= NotificationTextMax) return Build(reason, false);
            for (int n = reason.Length - 1; n > 0; n--)
            {
                string shortText = Build(reason.Substring(0, n).TrimEnd(), true);
                if (shortText.Length <= NotificationTextMax) return shortText;
            }
            return text;
        }

        public void SendDistributionEmail(int documentTransactionId, string loginUsername, string scheme, string hostString, string pathBase)
        {
            DocumentMaintenance documentMaintenance = documentMaintenanceRepo.Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = documentTransactionId }, null, db, 1, 1).FirstOrDefault();

            if (documentMaintenance != null)
            {
                DocumentControlMaintenance documentControlMaintenance = P4DMaintenanceRepo.Search(new DocumentControlMaintenance { DOCUMENT_CODE = documentMaintenance.DOCUMENT_CODE }, loginUsername, db, 1, 1).FirstOrDefault();

                if (documentControlMaintenance != null)
                {
                    CultureInfo cultureInfo = new CultureInfo("id-ID"); // Budaya Indonesia
                    DateTime date = (DateTime)documentControlMaintenance.DOCUMENT_DATE;
                    string dateString = date.ToString("dddd, d MMMM yyyy", cultureInfo);
                    IList<MSystem> emailTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "DISTRIBUTION_EMAIL_TEMPLATE" }, db, null, null);
                    IList<MSystem> notificationTemplate = MSystemRepo.Instance.Search(new MSystem { SYSTEM_TYPE = "DISTRIBUTION_NOTIFICATION" }, db, null, null);

                    IList<DocumentDistribution> documentDistributions = P4DMaintenanceRepo.SearchDocumentDistribution(
                        new DocumentDistribution { DOCUMENT_TRANSACTION_ID = documentTransactionId }, db, null, null);
                    if (documentDistributions.Count > 0)
                    {
                        // users of the division itself are told once, however many of its departments receive the document
                        HashSet<string> alreadySent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                        foreach (DocumentDistribution documentDistribution in documentDistributions)
                        {
                            List<User> divisionUsers = Services.NotificationRecipientService.ForDistributionDivision(db, documentDistribution.DIVISION)
                                .Where(x => alreadySent.Add(x.USERNAME)).ToList();
                            List<User> departmentUsers = Services.NotificationRecipientService.ForDistributionDepartment(db, int.Parse(documentDistribution.DEPARTMENT_ID));

                            foreach (List<User> recipients in new[] { divisionUsers, departmentUsers }.Where(x => x.Count > 0))
                            {
                                distributionEmail(emailTemplate, documentControlMaintenance, recipients, documentDistribution, dateString, scheme, hostString, pathBase);
                                distributionNotif(notificationTemplate, documentControlMaintenance, recipients.Select(x => x.USERNAME).ToList(), loginUsername);
                            }
                        }
                    }
                }
            }
        }

        public void distributionEmail(IList<MSystem> emailTemplate,
            DocumentControlMaintenance documentControlMaintenance, List<User> recipients,
            DocumentDistribution documentDistribution, string dateString, string scheme, string hostString, string pathBase)
        {
            User creator = UserRepo.Instance.GetByKey(new User { USERNAME = documentControlMaintenance.CREATED_BY }, db);

            string subject = emailTemplate.Where(x => x.SYSTEM_CODE == "SUBJECT").First().SYSTEM_VALUE
     .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE);
            string title = emailTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE;
            string body = emailTemplate.Where(x => x.SYSTEM_CODE == "BODY").First().SYSTEM_VALUE
                .Replace("{DEPARTMENT}", documentDistribution.DEPARTMENT_CODE + " - " + documentDistribution.DEPARTMENT_NAME)
                .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE)
                .Replace("{DOCUMENT_NAME}", documentControlMaintenance.DOCUMENT_NAME)
                .Replace("{DOCUMENT_DATE}", dateString)
                .Replace("{REVISION}", documentControlMaintenance.REVISION.ToString())
                .Replace("{CREATOR}", creator?.FULL_NAME ?? documentControlMaintenance.CREATED_BY)
                .Replace("{CREATOR_DIVISION}", documentControlMaintenance.DIVISION + " - " + documentControlMaintenance.DIVISION_NAME)
                .Replace("{CREATOR_DEPARTMENT}", documentControlMaintenance.DEPARTMENT_CODE + " - " + documentControlMaintenance.DEPARTMENT_NAME);
            string buttonLink = $"{scheme}://{hostString}{pathBase}" + emailTemplate.Where(x => x.SYSTEM_CODE == "BUTTON_LINK").First().SYSTEM_VALUE
                .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE);

            if (NotificationSettingRepo.Instance.IsEmailEnabled("DISTRIBUTION", db))
                EnqueueEmails(recipients, subject, title, body, buttonLink);
        }

        // One email per person: a failing address does not hold back the others.
        private void EnqueueEmails(List<User> recipients, string subject, string title, string body, string buttonLink)
        {
            foreach (User user in recipients.Where(x => x.CAN_EMAIL))
            {
                List<string> toAddresses = new List<string> { user.EMAIL };
                backgroundJobClient.Enqueue(() => EmailService.SendEmailAsync(toAddresses, subject, title, body, buttonLink));
            }
        }

        public void distributionNotif(IList<MSystem> notificationTemplate, DocumentControlMaintenance documentControlMaintenance,
            List<string> toUsername, string loginUsername)
        {

            if (toUsername.Count > 0)
            {
                foreach (string username in toUsername)
                {
                    Notification notification = new Notification
                    {
                        NOTIFICATION_TEXT = notificationTemplate.Where(x => x.SYSTEM_CODE == "TEXT").First().SYSTEM_VALUE
                            .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE),
                        NOTIFICATION_TITLE = notificationTemplate.Where(x => x.SYSTEM_CODE == "TITLE").First().SYSTEM_VALUE
                            .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE),
                        NOTIFICATION_URL = notificationTemplate.Where(x => x.SYSTEM_CODE == "URL").First().SYSTEM_VALUE
                            .Replace("{DOCUMENT_CODE}", documentControlMaintenance.DOCUMENT_CODE),
                        USERNAME = username,
                    };

                    DBResult result = NotificationRepo.Instance.Insert(notification, loginUsername, db);
                    if (result.status)
                    {
                        _hubContext.Clients.Group(username).SendAsync("ReceiveMessage", "New document distribution, check notification!");
                    }
                }
            }
        }

        // Sama dengan syarat tombolnya di _GridView: selain izin fungsi, sebagian aksi hanya
        // untuk jabatan Document Control. Null berarti diizinkan.
        JsonResult DenyP4D(string functionId, bool documentControlOnly = true)
        {
            JsonResult denied = DenyWithoutFunction(functionId);
            if (denied != null || !documentControlOnly || GetDocumentAccessControl() == true)
            {
                return denied;
            }
            return Json(new { status = false, message = "You are not authorized to perform this action." });
        }

        // Management System (2026-11-19): the Document Control actions are also limited to the
        // Document Control of the document's system (QA for QMS, SHE for K3L). The list already
        // shows only those; this closes a request sent directly. The document is found from
        // the registration, the distribution row or the transaction - whichever is given.
        JsonResult DenyP4DFor(string functionId, int? documentCtrlId = null, int? distributionId = null, int? documentTransactionId = null)
        {
            JsonResult denied = DenyP4D(functionId);
            if (denied != null) return denied;
            object found = Services.OrgChangeService.Scalar(db, @"SELECT COALESCE(@T,
                    (SELECT TOP 1 DOCUMENT_TRANSACTION_ID FROM dbo.TB_R_CTRL_DOCUMENT WHERE DOCUMENT_CTRL_ID = @C),
                    (SELECT TOP 1 DOCUMENT_TRANSACTION_ID FROM dbo.TB_R_DOCUMENT_DISTRIBUTION WHERE DISTRIBUTION_ID = @D))",
                ("@T", (object)documentTransactionId ?? DBNull.Value), ("@C", (object)documentCtrlId ?? DBNull.Value), ("@D", (object)distributionId ?? DBNull.Value));
            int? transactionId = found == null || found is DBNull ? null : Convert.ToInt32(found);
            if (transactionId != null && !Services.DocumentAccessService.IsDocumentControlFor(db, GetLoginUsername(), transactionId))
                return Json(new { status = false, message = "This document belongs to another management system; its own Document Control processes it." });
            return null;
        }

        [HttpPost]
        public JsonResult Delete(DocumentControlMaintenance data, string path)
        {
            JsonResult denied = DenyP4D("P4D-DELETE", false);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;

            try
            {
                result = P4DMaintenanceRepo.Delete(data, GetLoginUsername(), db);

                // SENGAJA TIDAK menghapus file fisik di sini (dulu ada, dihapus
                // 2026-08-16). TB_R_CTRL_DOCUMENT.FILE_PATH BUKAN file milik P4D
                // sendiri - sp_P4DMaintenance_Insert menyalin FILE_PATH apa
                // adanya dari TB_R_DOCUMENT saat registrasi P4D dibuat, jadi
                // path-nya menunjuk ke file SUMBER yang sama dengan yang dipakai
                // DocumentMaintenance/CopyRequest dkk. Delete P4D di
                // sini cuma soft-delete baris registrasi (Draft/Rejected saja,
                // lihat sp_P4DMaintenance_Delete) - dokumen sumbernya sendiri
                // bisa saja masih Approved/Published dan aktif dipakai di tempat
                // lain, jadi menghapus file fisiknya di sini akan merusak modul
                // lain yang sama sekali tidak terlibat dengan aksi delete P4D
                // ini. Penghapusan file fisik dokumen HANYA boleh terjadi lewat
                // modul yang benar-benar memilikinya (DocumentMaintenance), yang
                // sudah punya guard status sendiri.
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult ApproveReject(DocumentControlMaintenance data)
        {
            JsonResult denied = DenyP4DFor("Y".Equals(data.IS_APPROVED) ? "P4D-RECEIVE" : "P4D-REJECT", data.DOCUMENT_CTRL_ID);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;

            try
            {
                // the receive note (optional) is not the reject reason: Receive does not send REMARKS to the SP
                string receiveNote = "Y".Equals(data.IS_APPROVED) ? TemplateMarkerService.CleanText(data.REMARKS) : null;
                if (receiveNote != null && receiveNote.Length > 200) receiveNote = receiveNote.Substring(0, 200);
                result = P4DMaintenanceRepo.ApproveReject(data, GetLoginUsername(), db);
                // Receive dialog (2026-11-26): who received the hardcopy, when, and the note
                if (result.status && "Y".Equals(data.IS_APPROVED) && data.DOCUMENT_CTRL_ID != null)
                {
                    OrgChangeService.Execute(db,
                        "UPDATE dbo.TB_R_CTRL_DOCUMENT SET RECEIVED_BY = @u, RECEIVED_DT = GETDATE(), RECEIVE_NOTE = @n WHERE DOCUMENT_CTRL_ID = @id",
                        ("@u", GetLoginUsername()), ("@n", string.IsNullOrEmpty(receiveNote) ? DBNull.Value : receiveNote), ("@id", data.DOCUMENT_CTRL_ID));
                }
                // Receive (Y) maupun Reject (N) dikabari ke pendaftar (request Hendra 2026-11-05)
                if (result.status && data.DOCUMENT_CTRL_ID != null)
                {
                    string mode = "Y".Equals(data.IS_APPROVED) ? "receive" : "reject";
                    backgroundJobClient.Enqueue(() => SendP4DStatusEmail((int)data.DOCUMENT_CTRL_ID, GetLoginUsername(), mode,
                        this.Request.Scheme, this.Request.Host.ToString(), this.Request.PathBase.ToString(), mode == "reject" ? data.REMARKS : null));
                }

                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult UnReceive(DocumentControlMaintenance data)
        {
            JsonResult denied = DenyP4DFor("P4D-UNRECEIVE", data.DOCUMENT_CTRL_ID);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;

            try
            {
                result = P4DMaintenanceRepo.UnReceive(data, GetLoginUsername(), db);
                if (result.status && data.DOCUMENT_CTRL_ID != null)
                {
                    OrgChangeService.Execute(db,
                        "UPDATE dbo.TB_R_CTRL_DOCUMENT SET RECEIVED_BY = NULL, RECEIVED_DT = NULL, RECEIVE_NOTE = NULL WHERE DOCUMENT_CTRL_ID = @id",
                        ("@id", data.DOCUMENT_CTRL_ID));
                }
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // Stamp Layout (Hendra 2026-11-11). Stage 2: QMS chooses the stamp positions on Accept.
        // Stage 3: every Accept fixes the positions on the document (a copy of the category
        // layout, or its own), so later changes to the layout master never move the stamps of
        // an accepted document; changing them afterwards needs a reason and is logged.
        // Needs P4D-STAMPLAYOUT on top of Document Control access.
        bool CanAdjustStamp() => DenyP4D(StampFunctionId) == null;
        const string StampFunctionId = "P4D-STAMPLAYOUT";
        static readonly string[] AcceptedStatuses = { "2", "5", "6" }; // Accepted, Sent, Partially Sent

        // The registration and its document (current revision in TB_R_DOCUMENT), or null.
        DocumentMaintenance RegisteredDocument(int? documentCtrlId, out DocumentControlMaintenance registration)
        {
            registration = null;
            if (documentCtrlId == null) return null;
            registration = P4DMaintenanceRepo
                .Search(new DocumentControlMaintenance { DOCUMENT_CTRL_ID = documentCtrlId }, null, db, 1, 1).FirstOrDefault();
            if (registration?.DOCUMENT_TRANSACTION_ID == null) return null;
            return documentMaintenanceRepo
                .Search(new DocumentMaintenance { DOCUMENT_TRANSACTION_ID = registration.DOCUMENT_TRANSACTION_ID }, null, db, 1, 1)
                .FirstOrDefault();
        }

        // stampPositions of the dialog when customStamp is true; null otherwise. error is set when invalid.
        static List<StampLayoutService.Position> ParseStampPositions(bool customStamp, string stampPositions, out string error)
        {
            error = null;
            if (!customStamp) return null;
            List<StampLayoutService.Position> positions;
            try
            {
                positions = System.Text.Json.JsonSerializer.Deserialize<List<StampLayoutService.Position>>(stampPositions ?? "",
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (System.Text.Json.JsonException)
            {
                error = "Stamp positions are not valid.";
                return null;
            }
            error = StampLayoutService.Validate(positions, allowPages: true);
            return error == null ? positions : null;
        }

        // Fixes the document's positions: its own set, or a copy of the category layout now.
        void FixStampLayout(DocumentMaintenance document, List<StampLayoutService.Position> custom, string action, string reason)
        {
            bool isCustom = custom != null;
            StampLayoutService.SaveDocument(db, document.DOCUMENT_TRANSACTION_ID.Value, document.REVISION ?? 0,
                custom ?? StampLayoutService.Effective(db, document.DOCUMENT_ID),
                isCustom ? StampLayoutService.SourceCustom : StampLayoutService.SourceCategory,
                action, reason, GetLoginUsername());
        }

        /// <summary>
        /// Data for the stamp position dialog: the category layout, this revision's fixed or
        /// inherited positions (null when it has none yet), the log, and the unstamped PDF.
        /// mode "accept" before Accept, "change" afterwards (reason required).
        /// </summary>
        [HttpGet]
        public JsonResult StampLayoutInfo(int documentCtrlId)
        {
            JsonResult denied = DenyP4DFor(StampFunctionId, documentCtrlId);
            if (denied != null) return denied;

            try
            {
                DocumentMaintenance document = RegisteredDocument(documentCtrlId, out DocumentControlMaintenance registration);
                if (document == null)
                    return Json(new { status = false, message = "The registered document was not found." });

                int id = document.DOCUMENT_TRANSACTION_ID.Value, revision = document.REVISION ?? 0;
                var category = document.DOCUMENT_ID == null ? null
                    : StampLayoutService.Categories(db).FirstOrDefault(c => c.DOCUMENT_ID == document.DOCUMENT_ID);
                List<StampLayoutService.Position> own = StampLayoutService.LoadDocument(db, id, revision);
                List<StampLayoutService.HistoryItem> history = StampLayoutService.History(db, id);
                List<StampLayoutService.Position> categoryPositions = StampLayoutService.Effective(db, document.DOCUMENT_ID);
                // Positions fixed before the QR code existed (2026-11-27) have no QR row: the category's fills the gap.
                if (own.Count > 0)
                    own = own.Concat(categoryPositions.Where(c => !own.Any(o => o.PAGE_NO == null
                        && o.STAMP_TYPE == c.STAMP_TYPE && o.ORIENTATION == c.ORIENTATION))).ToList();

                return Json(new
                {
                    status = true,
                    mode = AcceptedStatuses.Contains(registration.STATUS) ? "change" : "accept",
                    documentTransactionId = id,
                    documentCode = document.DOCUMENT_CODE,
                    revision,
                    categoryName = category == null ? "Global" : category.DOCUMENT_CODE + " - " + category.DOCUMENT_NAME,
                    categoryHasOwn = category?.HAS_CUSTOM == true,
                    categoryPositions,
                    documentPositions = own.Count == 0 ? null : own,
                    documentSource = own.Count == 0 ? null : StampLayoutService.LoadDocumentSource(db, id, revision),
                    inheritedFrom = history.FirstOrDefault(h => h.ACTION == StampLayoutService.ActionInherit)?.REASON,
                    history = history.Select(h => new
                    {
                        h.ACTION,
                        h.SOURCE,
                        h.REVISION,
                        h.REASON,
                        h.CREATED_BY,
                        CREATED_DT = h.CREATED_DT.ToString("dd MMM yyyy HH:mm")
                    }),
                    sourceUrl = Url.Action("StampLayoutSource", "DocumentMaintenance", new { documentTransactionId = id })
                });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Second step of the registration. Always fixes the stamp positions on the document:
        /// with P4D-STAMPLAYOUT the dialog sends the choice (customStamp true = stampPositions,
        /// a full set as JSON; false = copy of the category layout); without it the category
        /// layout is copied.
        /// </summary>
        [HttpPost]
        public JsonResult Accept(DocumentControlMaintenance data, bool? customStamp, string stampPositions)
        {
            JsonResult denied = DenyP4DFor("P4D-RECEIVE", data.DOCUMENT_CTRL_ID);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;

            try
            {
                // Checked before Accept so a bad stamp choice never leaves a half-done Accept.
                bool custom = customStamp == true && CanAdjustStamp();
                List<StampLayoutService.Position> positions = ParseStampPositions(custom, stampPositions, out string error);
                if (error != null) return Json(new { status = false, message = error });

                result = P4DMaintenanceRepo.Accept(data, GetLoginUsername(), db);

                if (result.status)
                {
                    DocumentMaintenance document = RegisteredDocument(data.DOCUMENT_CTRL_ID, out _);
                    if (document != null)
                        FixStampLayout(document, positions, StampLayoutService.ActionAccept, null);
                }
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Changes the fixed stamp positions of an accepted registration (Stamp Layout stage 3).
        /// Reason required; logged. Copies already downloaded or printed keep their stamps.
        /// </summary>
        [HttpPost]
        public JsonResult ChangeStampLayout(int documentCtrlId, bool customStamp, string stampPositions, string reason)
        {
            JsonResult denied = DenyP4DFor(StampFunctionId, documentCtrlId);
            if (denied != null) return denied;

            reason = (reason ?? "").Trim();
            if (reason.Length < 5)
                return Json(new { status = false, message = "Enter the reason for changing the stamp position (at least 5 characters)." });
            if (reason.Length > 500)
                return Json(new { status = false, message = "The reason can be at most 500 characters." });

            try
            {
                List<StampLayoutService.Position> positions = ParseStampPositions(customStamp, stampPositions, out string error);
                if (error != null) return Json(new { status = false, message = error });

                DocumentMaintenance document = RegisteredDocument(documentCtrlId, out DocumentControlMaintenance registration);
                if (document == null)
                    return Json(new { status = false, message = "The registered document was not found." });
                if (!AcceptedStatuses.Contains(registration.STATUS))
                    return Json(new { status = false, message = "The stamp position can be changed only after the registration is accepted. Use Accept to set it." });

                FixStampLayout(document, positions, StampLayoutService.ActionChange, reason);
                return Json(new { status = true, message = "Stamp position changed. New copies use the new position." });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public IActionResult Download()
        {
            DataTable dt = new DataTable();
            /*
              { "data": "DOCUMENT_CODE", "name": "DOCUMENT_CODE" },
                { "data": "DOCUMENT_NAME", "name": "DOCUMENT_NAME" },
                { "data": "DIVISION", "name": "DIVISION" },
                { "data": "DEPARTMENT_NAME", "name": "DEPARTMENT_NAME" },
                { "data": "DOCUMENT_TYPE", "name": "DOCUMENT_TYPE" },
                { "data": "ITEM_CHANGED", "name": "ITEM_CHANGED" },
                { "data": "REASON", "name": "REASON" },
                { "data": "STATUS", "name": "STATUS" },
                { "data": "DOCUMENT_DATE", "name": "DOCUMENT_DATE" },
                { "data": "DISTRIBUTION", "name": "DISTRIBUTION" },
             */
            dt.Columns.Add("Document Code", typeof(string));
            dt.Columns.Add("Document Name", typeof(string));
            dt.Columns.Add("Division", typeof(string));
            dt.Columns.Add("Department", typeof(string));
            dt.Columns.Add("Document Type", typeof(string));
            dt.Columns.Add("Item Changed", typeof(string));
            dt.Columns.Add("Reason", typeof(string));
            dt.Columns.Add("Status", typeof(string));
            dt.Columns.Add("Document Date", typeof(string));

            DocumentControlMaintenance data = new DocumentControlMaintenance();
            var listData = P4DMaintenanceRepo.Search(data, null, db, 1, 0);

            DataRow row = dt.NewRow();
            row["Document Code"] = "Document Code";
            row["Document Name"] = "Document Name";
            row["Division"] = "Division";
            row["Department"] = "Department";
            row["Document Type"] = "Document Type";
            row["Item Changed"] = "Item Changed";
            row["Reason"] = "Reason";
            row["Status"] = "Status";
            row["Document Date"] = "Document Date";
            dt.Rows.Add(row);

            foreach (var item in listData)
            {
                row = dt.NewRow();
                row["Document Code"] = item.DOCUMENT_CODE.ToString();
                row["Document Name"] = item.DOCUMENT_NAME.ToString();
                row["Division"] = item.DIVISION.ToString();
                row["Department"] = item.DEPARTMENT_CODE.ToString();
                row["Document Type"] = item.DOCUMENT_TYPE.ToString();
                row["Item Changed"] = item.ITEM_CHANGED.ToString();
                row["Reason"] = item.REASON.ToString();
                row["Status"] = item.STATUS.ToString();
                row["Document Date"] = item.DOCUMENT_DATE.ToString();
                dt.Rows.Add(row);
            }

            string webRootPath = Environment.WebRootPath;

            using (FileStream stream = new FileStream(string.Concat(webRootPath, @"\Download\DOCUMENT\TemplateUpload.xlsx"), FileMode.Create, FileAccess.Write))
            {
                IWorkbook wb = new XSSFWorkbook();
                ISheet sheet = wb.CreateSheet("Sheet1");
                ICreationHelper cH = wb.GetCreationHelper();
                for (int i = 0; i < dt.Rows.Count; i++)
                {
                    IRow rowExcel = sheet.CreateRow(i);
                    for (int j = 0; j < dt.Columns.Count; j++)
                    {
                        NPOI.SS.UserModel.ICell cell = rowExcel.CreateCell(j);
                        cell.SetCellValue(cH.CreateRichTextString(dt.Rows[i].ItemArray[j].ToString()));
                    }
                }
                wb.Write(stream);
            }
            byte[] bytes = System.IO.File.ReadAllBytes(string.Concat(webRootPath, @"\Download\DOCUMENT\TemplateUpload.xlsx"));
            string fileName = "P4DDocumentListDownload.xlsx";

            return File(bytes, "application/force-download", fileName);

        }

        public ActionResult SearchDocumentApproval(DocumentDistribution data)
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
                var listData = P4DMaintenanceRepo.SearchDocumentDistribution(data, db, pageNumber, pageSize);
                var dataCount = P4DMaintenanceRepo.SearchDocumentDistribution(data, db, null, null).Count;
                recordsTotal = dataCount;
                var jsonData = new { draw = draw, recordsFiltered = recordsTotal, recordsTotal = recordsTotal, data = listData };
                return Ok(jsonData);
            }
            catch (Exception ex)
            {
                return Json("Error : " + ex.Message);
            }
        }

        [HttpPost]
        public async Task<JsonResult> AddEditDistributionAsync([FromBody] IList<DocumentDistribution> newDistributions)
        {
            JsonResult denied = DenyP4D("P4D-DISTRIBUTION", false);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;
            //string folderName = "/Upload/";
            //string webRootPath = Environment.WebRootPath;

            try
            {
                DocumentControlMaintenance documentControl = P4DMaintenanceRepo.Instance.Search(
                    new DocumentControlMaintenance { DOCUMENT_TRANSACTION_ID = newDistributions[0].DOCUMENT_TRANSACTION_ID }, null, db, 1, 1).FirstOrDefault();

                if (documentControl != null && (documentControl.STATUS == "0" || documentControl.STATUS == "3" || documentControl.STATUS == "4"))
                {
                    return Json(new { status = false, message = "ERROR: Document must be received first before it can be distributed" });
                }

                var existDistribution = P4DMaintenanceRepo.Instance.SearchDocumentDistribution(
                    new DocumentDistribution { DOCUMENT_TRANSACTION_ID = newDistributions[0].DOCUMENT_TRANSACTION_ID }, db, null, null);

                var tobeAddedDistribution = newDistributions.Where(obj1 => !existDistribution.Any(obj2 => obj2.DEPARTMENT_ID == obj1.DEPARTMENT_ID)).ToList();
                var tobeDeletedDistribution = existDistribution.Where(obj2 => !newDistributions.Any(obj1 => obj1.DEPARTMENT_ID == obj2.DEPARTMENT_ID)).ToList();

                if (tobeAddedDistribution.Count() > 0)
                {
                    foreach (var distribution in tobeAddedDistribution)
                    {
                        result = P4DMaintenanceRepo.InsertDistribution(distribution, GetLoginUsername(), db);
                        if (!result.status)
                        {
                            return Json(new { status = false, message = result.message });
                        }
                    }
                }

                if (tobeDeletedDistribution.Count() > 0)
                {
                    foreach (var distribution in tobeDeletedDistribution)
                    {
                        result = P4DMaintenanceRepo.DeleteDistribution(distribution, GetLoginUsername(), db);
                        if (!result.status)
                        {
                            return Json(new { status = false, message = result.message });
                        }
                    }
                }

                return Json(new { status = true, message = "Data Saved Successfully" });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Receive / Accept / Reject dialog (2026-11-26): who registered the hardcopy and when, and
        /// who received it with their note.
        /// </summary>
        public JsonResult ProcessInfo(int id)
        {
            try
            {
                var row = OrgChangeService.Query(db,
                    "SELECT C.CREATED_DT, C.RECEIVED_DT, C.RECEIVE_NOTE, C.REMARKS, C.STATUS, C.REJECTED_DT, " +
                    " COALESCE(CU.FULL_NAME, C.CREATED_BY) AS REGISTERED_BY, COALESCE(RU.FULL_NAME, C.RECEIVED_BY) AS RECEIVED_BY, " +
                    " COALESCE(JU.FULL_NAME, C.REJECTED_BY) AS REJECTED_BY " +
                    "FROM dbo.TB_R_CTRL_DOCUMENT C " +
                    "LEFT JOIN dbo.TB_M_USER CU ON CU.USERNAME = C.CREATED_BY " +
                    "LEFT JOIN dbo.TB_M_USER RU ON RU.USERNAME = C.RECEIVED_BY " +
                    "LEFT JOIN dbo.TB_M_USER JU ON JU.USERNAME = C.REJECTED_BY " +
                    "WHERE C.DOCUMENT_CTRL_ID = @id", ("@id", id)).FirstOrDefault();
                if (row == null) return Json(new { status = false, message = "The registration was not found." });
                return Json(new
                {
                    status = true,
                    registeredBy = row["REGISTERED_BY"],
                    registeredAt = row["CREATED_DT"],
                    receivedBy = row["RECEIVED_BY"],
                    receivedAt = row["RECEIVED_DT"],
                    receiveNote = row["RECEIVE_NOTE"],
                    // the rejection card on the grid (2026-12-09)
                    rejectReason = "3".Equals(row["STATUS"] as string) ? row["REMARKS"] : null,
                    rejectedBy = "3".Equals(row["STATUS"] as string) ? row["REJECTED_BY"] : null,
                    rejectedAt = "3".Equals(row["STATUS"] as string) ? row["REJECTED_DT"] : null,
                    // QMS markup (2026-12-10)
                    markupCount = MarkupCount(id, out int markupPages),
                    markupPages,
                    canMarkup = MarkupAccess(id).CanEdit,
                });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // ---------- QMS markup on a registration (2026-12-10, Hendra) ----------
        // Document Control marks the registered document up in the DCS viewer while checking it
        // (Draft / Checking). The registrant sees the marks when the registration is rejected, and
        // they stay with the revision in the history. The PDF itself is never changed.
        static readonly HashSet<string> MarkupKinds = new(StringComparer.Ordinal) { "PEN", "HIGHLIGHT", "BOX", "NOTE" };
        const int MarkupDataMax = 200000, MarkupNoteMax = 500;

        sealed class MarkupRights { public bool Found, CanView, CanEdit; public int? TransactionId; }

        MarkupRights MarkupAccess(int ctrlId)
        {
            var rights = new MarkupRights();
            string login = GetLoginUsername();
            if (login == null) return rights;

            var row = OrgChangeService.Query(db,
                "SELECT C.STATUS, C.DEPARTMENT_ID, C.CREATED_BY, C.DOCUMENT_TRANSACTION_ID, " +
                " COALESCE(D.DOCUMENT_CREATOR, H.DOCUMENT_CREATOR) AS DOCUMENT_CREATOR " +
                "FROM dbo.TB_R_CTRL_DOCUMENT C " +
                "LEFT JOIN dbo.TB_R_DOCUMENT D ON D.DOCUMENT_TRANSACTION_ID = C.DOCUMENT_TRANSACTION_ID " +
                "OUTER APPLY (SELECT TOP 1 DOCUMENT_CREATOR FROM dbo.TB_R_DOCUMENT_HISTORY X WHERE X.DOCUMENT_TRANSACTION_ID = C.DOCUMENT_TRANSACTION_ID) H " +
                "WHERE C.DOCUMENT_CTRL_ID = @id", ("@id", ctrlId)).FirstOrDefault();
            if (row == null) return rights;

            string status = (row["STATUS"] as string)?.Trim();
            bool documentControl = GetDocumentAccessControl() == true;
            bool sameDepartment = row["DEPARTMENT_ID"] is int dept && dept == GetLoginDepartmentId();
            bool own = string.Equals(row["CREATED_BY"] as string, login, StringComparison.OrdinalIgnoreCase)
                || string.Equals(row["DOCUMENT_CREATOR"] as string, login, StringComparison.OrdinalIgnoreCase);

            rights.Found = true;
            rights.TransactionId = row["DOCUMENT_TRANSACTION_ID"] as int?;
            rights.CanView = documentControl || sameDepartment || own;
            rights.CanEdit = documentControl && (status == "0" || status == "1") && DenyWithoutFunction("P4D-REJECT") == null;
            return rights;
        }

        // Document Preparation (2026-12-10): the registration of a revision, for the rejection card on
        // its Registration Status - the registrant usually looks there, not in Document Registration.
        [HttpPost]
        public JsonResult RegistrationInfo(int documentTransactionId)
        {
            try
            {
                var ctrl = OrgChangeService.Query(db,
                    "SELECT TOP 1 C.DOCUMENT_CTRL_ID, C.STATUS, C.REMARKS, ISNULL(C.REJECTED_DT, C.CHANGED_DT) AS REJECTED_DT, " +
                    " COALESCE(U.FULL_NAME, C.REJECTED_BY, C.CHANGED_BY) AS REJECTED_BY " +
                    "FROM dbo.TB_R_CTRL_DOCUMENT C LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = ISNULL(C.REJECTED_BY, C.CHANGED_BY) " +
                    "WHERE C.DOCUMENT_TRANSACTION_ID = @t AND ISNULL(C.DELETE_FLAG, 0) = 0 AND ISNULL(C.OPERATION_TYPE, 1) = 1 AND C.STATUS <> '4' " +
                    "ORDER BY C.DOCUMENT_CTRL_ID DESC", ("@t", documentTransactionId)).FirstOrDefault();
                if (ctrl == null) return Json(new { status = false, message = "This document has not been registered in Document Registration." });

                int ctrlId = (int)ctrl["DOCUMENT_CTRL_ID"];
                if (!MarkupAccess(ctrlId).CanView) return Json(new { status = false, message = "You are not authorized to see this registration." });

                bool rejected = "3".Equals((ctrl["STATUS"] as string)?.Trim());
                return Json(new
                {
                    status = true,
                    ctrlId,
                    rejectReason = rejected ? ctrl["REMARKS"] : null,
                    rejectedBy = rejected ? ctrl["REJECTED_BY"] : null,
                    rejectedAt = rejected ? ctrl["REJECTED_DT"] : null,
                    markupCount = MarkupCount(ctrlId, out _),
                });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        int MarkupCount(int ctrlId, out int pages)
        {
            var row = OrgChangeService.Query(db,
                "SELECT COUNT(*) AS N, COUNT(DISTINCT PAGE_NO) AS P FROM dbo.TB_R_P4D_MARKUP WHERE DOCUMENT_CTRL_ID = @id AND DELETE_FLAG = 0",
                ("@id", ctrlId)).FirstOrDefault();
            pages = row?["P"] is int p ? p : 0;
            return row?["N"] is int n ? n : 0;
        }

        public JsonResult GetMarkup(int ctrlId)
        {
            try
            {
                MarkupRights rights = MarkupAccess(ctrlId);
                if (!rights.Found || !rights.CanView) return Json(new { status = false, message = "You are not authorized to see the markup of this document." });

                string login = GetLoginUsername();
                var marks = OrgChangeService.Query(db,
                    "SELECT M.MARK_ID, M.PAGE_NO, M.KIND, M.COLOR, M.DATA, M.NOTE_TEXT, M.CREATED_BY, M.CREATED_DT, " +
                    " COALESCE(U.FULL_NAME, M.CREATED_BY) AS CREATED_NAME " +
                    "FROM dbo.TB_R_P4D_MARKUP M LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = M.CREATED_BY " +
                    "WHERE M.DOCUMENT_CTRL_ID = @id AND M.DELETE_FLAG = 0 ORDER BY M.PAGE_NO, M.MARK_ID", ("@id", ctrlId))
                    .Select(r => new
                    {
                        id = r["MARK_ID"],
                        page = r["PAGE_NO"],
                        kind = r["KIND"],
                        color = r["COLOR"],
                        data = r["DATA"],
                        note = r["NOTE_TEXT"],
                        by = r["CREATED_NAME"],
                        at = r["CREATED_DT"],
                        mine = string.Equals(r["CREATED_BY"] as string, login, StringComparison.OrdinalIgnoreCase),
                    }).ToList();
                return Json(new { status = true, canEdit = rights.CanEdit, marks });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult AddMark(int ctrlId, int page, string kind, string color, string data, string note)
        {
            try
            {
                MarkupRights rights = MarkupAccess(ctrlId);
                if (!rights.CanEdit) return Json(new { status = false, message = "Markup is only possible while Document Control checks the registration (Draft or Checking)." });

                kind = (kind ?? "").Trim().ToUpperInvariant();
                note = TemplateMarkerService.CleanText(note);
                if (!MarkupKinds.Contains(kind)) return Json(new { status = false, message = "Unknown markup type." });
                if (page < 1 || page > 5000) return Json(new { status = false, message = "Invalid page." });
                if (color == null || !System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$")) return Json(new { status = false, message = "Invalid colour." });
                if (string.IsNullOrEmpty(data) || data.Length > MarkupDataMax) return Json(new { status = false, message = "The markup is empty or too large." });
                if (kind == "NOTE" && string.IsNullOrEmpty(note)) return Json(new { status = false, message = "Write the note first." });
                if (note != null && note.Length > MarkupNoteMax) return Json(new { status = false, message = $"A note can be at most {MarkupNoteMax} characters." });

                // only numbers between 0 and 1 (positions on the page)
                using (var json = System.Text.Json.JsonDocument.Parse(data))
                {
                    if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array || json.RootElement.GetArrayLength() == 0)
                        return Json(new { status = false, message = "Invalid markup." });
                    foreach (var point in json.RootElement.EnumerateArray())
                    {
                        if (point.ValueKind != System.Text.Json.JsonValueKind.Array || point.GetArrayLength() != 2) return Json(new { status = false, message = "Invalid markup." });
                        foreach (var v in point.EnumerateArray())
                            if (v.ValueKind != System.Text.Json.JsonValueKind.Number || v.GetDouble() < -0.05 || v.GetDouble() > 1.05) return Json(new { status = false, message = "Invalid markup." });
                    }
                }

                var inserted = OrgChangeService.Query(db,
                    "INSERT INTO dbo.TB_R_P4D_MARKUP (DOCUMENT_CTRL_ID, DOCUMENT_TRANSACTION_ID, PAGE_NO, KIND, COLOR, DATA, NOTE_TEXT, CREATED_BY, CREATED_DT) " +
                    "OUTPUT INSERTED.MARK_ID, INSERTED.CREATED_DT VALUES (@c, @t, @p, @k, @col, @d, @n, @u, GETDATE())",
                    ("@c", ctrlId), ("@t", (object)rights.TransactionId ?? DBNull.Value), ("@p", page), ("@k", kind), ("@col", color.ToUpperInvariant()),
                    ("@d", data), ("@n", (object)note ?? DBNull.Value), ("@u", GetLoginUsername())).First();
                User me = UserRepo.Instance.GetByKey(new User { USERNAME = GetLoginUsername() }, db);
                return Json(new { status = true, id = inserted["MARK_ID"], at = inserted["CREATED_DT"], by = me?.FULL_NAME ?? GetLoginUsername() });
            }
            catch (System.Text.Json.JsonException)
            {
                return Json(new { status = false, message = "Invalid markup." });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult DeleteMark(int markId)
        {
            try
            {
                var mark = OrgChangeService.Query(db, "SELECT DOCUMENT_CTRL_ID, CREATED_BY FROM dbo.TB_R_P4D_MARKUP WHERE MARK_ID = @id AND DELETE_FLAG = 0", ("@id", markId)).FirstOrDefault();
                if (mark == null) return Json(new { status = false, message = "The markup was not found." });
                if (!MarkupAccess((int)mark["DOCUMENT_CTRL_ID"]).CanEdit) return Json(new { status = false, message = "The markup can no longer be changed." });
                if (!string.Equals(mark["CREATED_BY"] as string, GetLoginUsername(), StringComparison.OrdinalIgnoreCase))
                    return Json(new { status = false, message = "You can only remove your own markup." });

                OrgChangeService.Execute(db, "UPDATE dbo.TB_R_P4D_MARKUP SET DELETE_FLAG = 1, DELETED_BY = @u, DELETED_DT = GETDATE() WHERE MARK_ID = @id",
                    ("@u", GetLoginUsername()), ("@id", markId));
                return Json(new { status = true });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Distribute Copies dialog (2026-11-26): every active department (grouped by division in
        /// the page), the distributions of this document with their sent / accepted state, and the
        /// departments the previous revision went to ("Same as Rev. n").
        /// </summary>
        public JsonResult DistributionPlan(int documentTransactionId)
        {
            try
            {
                var departments = OrgChangeService.Query(db,
                    "SELECT D.DEPARTMENT_ID, D.DEPARTMENT_CODE, D.DEPARTMENT_NAME, D.DIVISION, V.DIVISION_NAME " +
                    "FROM dbo.TB_M_DEPARTMENT D " +
                    "LEFT JOIN dbo.TB_M_DIVISION V ON V.DIVISION_CODE = D.DIVISION AND ISNULL(V.DELETE_FLAG, 0) = 0 " +
                    "WHERE ISNULL(D.DELETE_FLAG, 0) = 0 AND (D.VALID_TO IS NULL OR D.VALID_TO >= CAST(GETDATE() AS date)) " +
                    "ORDER BY D.DIVISION, D.DEPARTMENT_CODE");

                var distributions = OrgChangeService.Query(db,
                    "SELECT A.DISTRIBUTION_ID, A.DEPARTMENT_ID, A.STATUS, A.DISTRIBUTION_DATE, " +
                    " ISNULL(A.DEPARTMENT_CODE, C.DEPARTMENT_CODE) AS DEPARTMENT_CODE, ISNULL(A.DEPARTMENT_NAME, C.DEPARTMENT_NAME) AS DEPARTMENT_NAME, " +
                    " ISNULL(A.DIVISION, C.DIVISION) AS DIVISION, ISNULL(A.DIVISION_NAME, V.DIVISION_NAME) AS DIVISION_NAME, " +
                    " PH.CREATED_DT AS ACCEPTED_DT, COALESCE(PU.FULL_NAME, PH.CREATED_BY) AS ACCEPTED_BY " +
                    "FROM dbo.TB_R_DOCUMENT_DISTRIBUTION A " +
                    "LEFT JOIN dbo.TB_M_DEPARTMENT C ON C.DEPARTMENT_ID = A.DEPARTMENT_ID " +
                    "LEFT JOIN dbo.TB_M_DIVISION V ON V.DIVISION_CODE = ISNULL(A.DIVISION, C.DIVISION) " +
                    "OUTER APPLY (SELECT TOP 1 H.CREATED_DT, H.CREATED_BY FROM dbo.TB_R_PUBLISH_HISTORY H " +
                    "   JOIN dbo.TB_R_CTRL_DOCUMENT PCT ON PCT.DOCUMENT_CTRL_ID = H.DOCUMENT_CTRL_ID " +
                    "   WHERE PCT.DOCUMENT_TRANSACTION_ID = A.DOCUMENT_TRANSACTION_ID AND H.DEPARTMENT_ID = A.DEPARTMENT_ID " +
                    "   ORDER BY H.CREATED_DT) PH " +
                    "LEFT JOIN dbo.TB_M_USER PU ON PU.USERNAME = PH.CREATED_BY " +
                    "WHERE A.DOCUMENT_TRANSACTION_ID = @id ORDER BY A.DISTRIBUTION_ID", ("@id", documentTransactionId));

                // the latest earlier revision (same number, or the number it replaced) that was distributed
                var previous = OrgChangeService.Query(db,
                    "SELECT TOP 1 P.DOCUMENT_TRANSACTION_ID, P.REVISION, P.DOCUMENT_CODE " +
                    "FROM dbo.TB_R_DOCUMENT T " +
                    "JOIN dbo.TB_R_DOCUMENT P ON P.DOCUMENT_TRANSACTION_ID <> T.DOCUMENT_TRANSACTION_ID " +
                    "  AND (P.DOCUMENT_CODE = T.DOCUMENT_CODE OR P.DOCUMENT_CODE = T.PREVIOUS_DOCUMENT_CODE) " +
                    "  AND (P.DOCUMENT_CODE <> T.DOCUMENT_CODE OR P.REVISION < T.REVISION) " +
                    "WHERE T.DOCUMENT_TRANSACTION_ID = @id " +
                    "  AND EXISTS (SELECT 1 FROM dbo.TB_R_DOCUMENT_DISTRIBUTION X WHERE X.DOCUMENT_TRANSACTION_ID = P.DOCUMENT_TRANSACTION_ID) " +
                    "ORDER BY CASE WHEN P.DOCUMENT_CODE = T.DOCUMENT_CODE THEN 0 ELSE 1 END, P.REVISION DESC, P.DOCUMENT_TRANSACTION_ID DESC",
                    ("@id", documentTransactionId)).FirstOrDefault();
                object previousInfo = null;
                if (previous != null)
                {
                    var ids = OrgChangeService.Query(db,
                        "SELECT DISTINCT DEPARTMENT_ID FROM dbo.TB_R_DOCUMENT_DISTRIBUTION WHERE DOCUMENT_TRANSACTION_ID = @p",
                        ("@p", previous["DOCUMENT_TRANSACTION_ID"])).Select(r => Convert.ToInt32(r["DEPARTMENT_ID"])).ToList();
                    previousInfo = new { code = previous["DOCUMENT_CODE"], revision = previous["REVISION"], departmentIds = ids };
                }

                return Json(new { status = true, departments, distributions, previous = previousInfo });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetByKeyDistribution(DocumentDistribution data)
        {
            try
            {
                DocumentDistribution result = P4DMaintenanceRepo.GetByKeyDistribution(data, db);
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult DeleteDistribution(DocumentDistribution data, string path)
        {
            JsonResult denied = DenyP4D("P4D-DISTRIBUTION", false);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;
            string webRootPath = Environment.WebRootPath;

            try
            {
                result = P4DMaintenanceRepo.DeleteDistribution(data, GetLoginUsername(), db);

                //if (result.status)
                //{
                //    if (data.FILE_PATH != null)
                //    {
                //        string pathCheck = webRootPath + data.FILE_PATH.Trim();
                //        //Delete File
                //        if (System.IO.File.Exists(pathCheck))
                //        {
                //            System.IO.File.Delete(pathCheck);
                //        }
                //    }
                //}

                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult DeleteDistributionMultiple(List<int> distributionIds)
        {
            JsonResult denied = DenyP4D("P4D-DISTRIBUTION", false);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;
            string webRootPath = Environment.WebRootPath;

            try
            {
                foreach (var distributionId in distributionIds)
                {
                    result = P4DMaintenanceRepo.DeleteDistribution(new DocumentDistribution { DISTRIBUTION_ID = distributionId }, GetLoginUsername(), db);
                }

                return Json(new { status = true, message = "Data Deleted Successfully" });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult SendDistribution(DocumentDistribution data, string path)
        {
            JsonResult denied = DenyP4DFor("P4D-SEND", null, data.DISTRIBUTION_ID, data.DOCUMENT_TRANSACTION_ID);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;
            string webRootPath = Environment.WebRootPath;

            try
            {
                result = P4DMaintenanceRepo.SendDistribution(data, GetLoginUsername(), db);

                //if (result.status)
                //{
                //    if (data.FILE_PATH != null)
                //    {
                //        string pathCheck = webRootPath + data.FILE_PATH.Trim();
                //        //Delete File
                //        if (System.IO.File.Exists(pathCheck))
                //        {
                //            System.IO.File.Delete(pathCheck);
                //        }
                //    }
                //}

                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult SendDistributionAll(DocumentDistribution data, string path)
        {
            JsonResult denied = DenyP4DFor("P4D-SEND", null, data.DISTRIBUTION_ID, data.DOCUMENT_TRANSACTION_ID);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;
            string webRootPath = Environment.WebRootPath;

            try
            {
                result = P4DMaintenanceRepo.SendDistributionAll(data, GetLoginUsername(), db);
                if (result.status)
                {
                    DocumentControlMaintenance p4d = P4DMaintenanceRepo.Search(new DocumentControlMaintenance { DOCUMENT_TRANSACTION_ID = data.DOCUMENT_TRANSACTION_ID }, null, db, 1, 1).FirstOrDefault();
                    if (p4d?.DOCUMENT_CTRL_ID != null)
                    {
                        backgroundJobClient.Enqueue(() => SendP4DStatusEmail((int)p4d.DOCUMENT_CTRL_ID, GetLoginUsername(), "distributed",
                            this.Request.Scheme, this.Request.Host.ToString(), this.Request.PathBase.ToString(), null));
                    }

                    backgroundJobClient.Enqueue(() => SendDistributionEmail((int)data.DOCUMENT_TRANSACTION_ID, GetLoginUsername(),
                        this.Request.Scheme, this.Request.Host.ToString(), this.Request.PathBase.ToString()));
                }

                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetDocumentTransactionSentByDepartment(string q, string pageLimit, string page, string param)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                DocumentControlMaintenance oDocumentMaintenance = new DocumentControlMaintenance();
                oDocumentMaintenance.STATUS = "2,5";

                if (q != "")
                    oDocumentMaintenance.DOCUMENT_CODE = '*' + q + '*';
                if (param != "")
                    oDocumentMaintenance.DEPARTMENT_ID = int.Parse(param);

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

                IList<DocumentControlMaintenance> dataList = P4DMaintenanceRepo.Search(oDocumentMaintenance, null, db, null, null)
                    .GroupBy(x => new { x.DOCUMENT_CODE }).Select(x => x.FirstOrDefault()).Skip(skip).Take(int.Parse(pageLimit)).ToList();

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.DOCUMENT_CODE, id = data.DOCUMENT_TRANSACTION_ID.ToString() });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }
    }
}
