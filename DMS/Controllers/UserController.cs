using System.Data;
using System.Text;
using System.Globalization;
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
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace DMS.Controllers
{
    public class UserController : BaseController
    {
        DBContext db;
        private IWebHostEnvironment Environment;
        private readonly IBackgroundJobClient backgroundJobClient;
        private EmailService EmailService;
        private IHubContext<NotificationsHub> _hubContext;

        public UserController(DBContext db, IWebHostEnvironment environment, IOptions<EmailConfiguration> options,
            IBackgroundJobClient backgroundJobClient, IHubContext<NotificationsHub> hubContext)
        {
            this.db = db;
            Environment = environment;
            EmailService = new EmailService(options, environment);
            this.backgroundJobClient = backgroundJobClient;
            _hubContext = hubContext;
        }

        private UserRepo userRepo = UserRepo.Instance;
        private RoleRepo roleRepo = RoleRepo.Instance;
        private LoginRepo loginRepo = LoginRepo.Instance;
        private PositionMasterRepo positionRepo = PositionMasterRepo.Instance;
        private MSystemRepo mSystemRepo = MSystemRepo.Instance;

        // Update FULL_NAME/SIGNATURE_PATH tidak menyentuh dokumen manapun secara
        // langsung - PDF pengesahan yang sudah kepajang di cache DOCUMENT_TEMP tetap
        // pakai data lama sampai cache-nya dibuang. Daripada melacak dokumen mana saja
        // yang melibatkan user ini sebagai pembuat/approver, cukup buang seluruh cache
        // pengesahan begitu ada perubahan profile; preview berikutnya otomatis generate
        // ulang dengan data terbaru (biayanya cuma delay sekali di preview pertama).
        private void ClearPengesahanPdfCache()
        {
            try
            {
                // the shared caches only, each under its lock; the per-request copies being viewed
                // right now stay (PreviewFileService, 2026-11-21)
                DMS.Services.PreviewFileService.DeleteAllCaches();
            }
            catch
            {
                // Best-effort - kegagalan hapus cache tidak boleh menggagalkan update profile.
            }
        }

        public ActionResult Index()
        {
            if (HttpContext.Session.GetString("USERNAME") == null)
            {
                return Redirect("/Auth/Login");
            }
            else
            {
                string menuURLList = HttpContext.Session.GetString("menuURL");

                if (!menuURLList.Contains("/User/Index"))
                {
                    Response.StatusCode = 403;
                    return View("Error403");
                }
            }

            // add authorization function
            ViewData["Add"] = HttpContext.Session.GetString("functionList").Contains("USER-ADD");
            ViewData["Edit"] = HttpContext.Session.GetString("functionList").Contains("USER-EDIT");
            ViewData["Delete"] = HttpContext.Session.GetString("functionList").Contains("USER-DELETE");
            ViewData["Position"] = HttpContext.Session.GetString("functionList").Contains("USER-POSITION");
            ViewData["Restore"] = HttpContext.Session.GetString("functionList").Contains("USER-RESTORE");

            ViewData["Title"] = "User Management";

            // New User form (2026-11-26): what each role may do, and whether an uploaded
            // signature is used at all (only with the UPLOAD signing method).
            try { ViewData["RoleDescriptions"] = Services.UserAccountService.RoleDescriptions(db); }
            catch { ViewData["RoleDescriptions"] = new Dictionary<string, string>(); }
            try { ViewData["SignatureMethod"] = Services.SignatureService.ActiveMethod(db); }
            catch { ViewData["SignatureMethod"] = ""; }

            return View();
        }

        [RequireMenu("/User/Index")]
        public ActionResult Search(User data, bool initialMode, bool showDeleted = false)
        {
            try
            {
                if (data.USERNAME != null)
                {
                    data.USERNAME = '*' + data.USERNAME + '*';
                }
                if (data.FULL_NAME != null)
                {
                    data.FULL_NAME = '*' + data.FULL_NAME + '*';
                }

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
                    var userData = userRepo.Search(data, db, pageNumber, pageSize, showDeleted);
                    var dataCount = userRepo.Search(data, db, null, null, showDeleted).Count;
                    recordsTotal = dataCount;
                    var jsonData = new { draw = draw, recordsFiltered = recordsTotal, recordsTotal = recordsTotal, data = userData };
                    return Ok(jsonData);
                }
            }
            catch (Exception ex)
            {
                return Json("Error : " + ex.Message);
            }
        }

        [RequireMenu("/User/Index")]
        public JsonResult GetByKey(User data)
        {
            try
            {
                User result = userRepo.GetByKey(data, db);
                if (result != null) result.DOCUMENT_NAME = Services.UserDocumentName.Get(db, result.USERNAME);
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [RequireMenu("/User/Index")]
        public ActionResult SearchAll(User data)
        {
            try
            {
                var draw = Request.Form["draw"].FirstOrDefault();
                var start = Request.Form["start"].FirstOrDefault();
                var length = Request.Form["length"].FirstOrDefault();
                int pageSize = length != null ? Convert.ToInt32(length) : 0;
                int skip = start != null ? Convert.ToInt32(start) : 0;
                int pageNumber = skip / pageSize + 1;

                var userData = userRepo.SearchAll(data, db, pageNumber, pageSize);
                HashSet<string> emailOff = Services.NotificationRecipientService.EmailOffUsernames(db);
                foreach (UserListItem item in userData) item.EMAIL_ENABLED = !emailOff.Contains(item.USERNAME);
                var dataCount = userRepo.SearchAll(data, db, null, null).Count;
                var jsonData = new { draw = draw, recordsFiltered = dataCount, recordsTotal = dataCount, data = userData };
                return Ok(jsonData);
            }
            catch (Exception ex)
            {
                return Json("Error : " + ex.Message);
            }
        }

        [RequireMenu("/User/Index")]
        public IActionResult DownloadExcel()
        {
            IList<UserListItem> listData = userRepo.SearchAll(new User(), db, null, null);
            HashSet<string> emailOff = Services.NotificationRecipientService.EmailOffUsernames(db);

            IWorkbook workbook = new XSSFWorkbook();
            ISheet sheet = workbook.CreateSheet("Users");

            string[] headers = { "No", "Username", "Employee ID", "Full Name", "Email", "Phone", "Department", "Role", "Login Type", "Status", "Email Notification" };

            IRow headerRow = sheet.CreateRow(0);
            for (int col = 0; col < headers.Length; col++)
            {
                headerRow.CreateCell(col).SetCellValue(headers[col]);
            }

            int rowIndex = 1;
            int no = 1;
            foreach (UserListItem item in listData)
            {
                IRow row = sheet.CreateRow(rowIndex);
                row.CreateCell(0).SetCellValue(no);
                row.CreateCell(1).SetCellValue(item.USERNAME);
                row.CreateCell(2).SetCellValue(item.REG_NO);
                row.CreateCell(3).SetCellValue(item.FULL_NAME);
                row.CreateCell(4).SetCellValue(item.EMAIL);
                row.CreateCell(5).SetCellValue(item.PHONE);
                row.CreateCell(6).SetCellValue(item.DEPARTMENT_CODE != null ? item.DEPARTMENT_CODE + " - " + item.DEPARTMENT_NAME : "");
                row.CreateCell(7).SetCellValue(item.ROLE_NAME);
                row.CreateCell(8).SetCellValue(item.AD_USER == "1" ? "AD" : "Local");
                row.CreateCell(9).SetCellValue(item.DELETE_FLAG == "1" ? "Inactive" : "Active");
                row.CreateCell(10).SetCellValue(emailOff.Contains(item.USERNAME) ? "Off" : "On");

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
                "USERS-" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".xlsx");
        }

        // Profile memakai action ini untuk akunnya sendiri. Role dan jenis login tidak boleh
        // berubah lewat Profile, jadi nilainya diambil dari data tersimpan.
        JsonResult DenyUserEdit(string screenMode, User data)
        {
            if (string.Equals(screenMode, "ADD", StringComparison.OrdinalIgnoreCase))
            {
                return DenyWithoutFunction("USER-ADD");
            }

            if (DenyWithoutFunction("USER-EDIT") == null)
            {
                return null;
            }

            JsonResult denied = DenyUnlessSelfOrFunction(data.USERNAME, "USER-EDIT");
            if (denied != null)
            {
                return denied;
            }

            UserProfileDetail stored = userRepo.GetProfileDetail(new User { USERNAME = GetLoginUsername() }, db);
            data.ROLE_ID = stored?.ROLE_ID;
            data.AD_USER = stored?.AD_USER;
            return null;
        }

        [HttpPost]
        public async Task<JsonResult> AddEditAsync(string screenMode, User data)
        {
            JsonResult denied = DenyUserEdit(screenMode, data);
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;
            string folderName = "/Upload/";
            string webRootPath = Environment.WebRootPath;

            // A name pasted from Excel can carry a tab or stray spaces; a trailing tab kept the
            // approver's name from printing on the approval sheet (2026-11-25).
            if (data != null) data.FULL_NAME = Services.TemplateMarkerService.CleanText(data.FULL_NAME);
            string documentName = Services.TemplateMarkerService.CleanText(Request.Form["DOCUMENT_NAME"].FirstOrDefault());
            if (documentName != null && documentName.Length > Services.UserDocumentName.MaxLength)
            {
                return Json(new { status = false, message = $"Name on Documents can be at most {Services.UserDocumentName.MaxLength} characters." });
            }

            // New User redesign (2026-11-26): checks that used to fail one by one inside the SPs,
            // plus the ones the SPs never made (Reg No in use, password rules, the position).
            bool isAdd = string.Equals(screenMode, "ADD", StringComparison.OrdinalIgnoreCase);
            bool isAdUser = data?.AD_USER == "1";
            // New User: the position is required. Edit User (2026-11-27): saved when one is chosen.
            bool sendsPosition = Request.Form.ContainsKey("POSITION_ID") && DenyWithoutFunction("USER-POSITION") == null
                && (isAdd || !string.IsNullOrWhiteSpace(Request.Form["POSITION_ID"].FirstOrDefault()));
            bool mustChange = Request.Form["MUST_CHANGE_PASSWORD"].FirstOrDefault() == "1";
            string resetPassword = Request.Form["RESET_PASSWORD"].FirstOrDefault();
            if (data != null)
            {
                data.USERNAME = data.USERNAME?.Trim();
                data.REG_NO = data.REG_NO?.Trim();
                data.EMAIL = data.EMAIL?.Trim();

                string taken = (isAdd ? Services.UserAccountService.Taken(db, "USERNAME", data.USERNAME, null) : null)
                    ?? Services.UserAccountService.Taken(db, "REG_NO", data.REG_NO, isAdd ? null : data.USERNAME);
                if (taken != null)
                {
                    return Json(new { status = false, message = taken });
                }

                if (isAdd && !isAdUser && data.PASSWORD != null)
                {
                    string weak = Services.UserAccountService.CheckPassword(data.PASSWORD);
                    if (weak != null) return Json(new { status = false, message = weak });
                }
                if (!isAdd && data.PASSWORD != null && !isAdUser)
                {
                    string weak = Services.UserAccountService.CheckPassword(data.PASSWORD);
                    if (weak != null) return Json(new { status = false, message = weak });
                }
                if (!string.IsNullOrEmpty(resetPassword))
                {
                    if (isAdd || isAdUser || DenyWithoutFunction("USER-EDIT") != null
                        || string.Equals(data.USERNAME, GetLoginUsername(), StringComparison.OrdinalIgnoreCase))
                    {
                        return Json(new { status = false, message = "Use Change Password on your profile to change your own password." });
                    }
                    string weak = Services.UserAccountService.CheckPassword(resetPassword);
                    if (weak != null) return Json(new { status = false, message = weak });
                }
                if (sendsPosition && string.IsNullOrWhiteSpace(Request.Form["POSITION_ID"].FirstOrDefault()))
                {
                    return Json(new { status = false, message = "Choose the user's position." });
                }
            }

            try
            {
                if (Request.Form.Files.Count > 0)
                {
                    IFormFile file = Request.Form.Files[0];
                    MSystem mSystem = mSystemRepo.GetByKey(new MSystem { SYSTEM_TYPE = "UPLOAD_FOLDER", SYSTEM_CODE = "USER" }, db);

                    string extension = Path.GetExtension(file.FileName);
                    string path = folderName + mSystem.SYSTEM_VALUE.Trim();
                    string pathSave = DMS.Services.UploadPath.Root + folderName + mSystem.SYSTEM_VALUE.Trim();
                    if (!Directory.Exists(pathSave))
                    {
                        Directory.CreateDirectory(pathSave);
                    }

                    if (data.FILE_PATH != null)
                    {
                        string pathCheck = Services.UploadPath.Resolve(webRootPath, data.FILE_PATH);
                        //Delete File
                        if (System.IO.File.Exists(pathCheck))
                        {
                            System.IO.File.Delete(pathCheck);
                        }
                    }

                    //save jpg to local storage - a name no other upload has (UploadPath.CreateUniqueFile)
                    string fileName;
                    using (var stream = DMS.Services.UploadPath.CreateUniqueFile(pathSave, "User", extension, out fileName))
                    {
                        await file.CopyToAsync(stream);
                    }
                    data.FILE_PATH = path + fileName;
                }

                if (screenMode == "ADD")
                {
                    if (data.AD_USER != "1")
                    {
                        if (string.IsNullOrEmpty(data.PASSWORD) || string.IsNullOrEmpty(data.CONFIRM_PASSWORD))
                        {
                            return Json(new { status = false, message = "Password and Confirm Password must both be filled." });
                        }

                        //Encrypt to MD5 with key
                        data.PASSWORD = EncryptWithKey(data.PASSWORD);
                        data.CONFIRM_PASSWORD = EncryptWithKey(data.CONFIRM_PASSWORD);
                    }

                    // The user, the position, Name on Documents and the first-login flag are
                    // saved together: a user without a position could log in but do nothing.
                    using (var tx = db.Database.BeginTransaction())
                    {
                        result = userRepo.Insert(data, GetLoginUsername(), db);

                        if (result.status && sendsPosition)
                        {
                            DBResult positionResult = SavePositionFromForm(data.USERNAME);
                            if (!positionResult.status) result = positionResult;
                        }

                        if (result.status)
                        {
                            if (!isAdUser && mustChange)
                            {
                                Services.UserAccountService.SetMustChangePassword(db, data.USERNAME, true);
                            }
                            if (Request.Form.ContainsKey("DOCUMENT_NAME"))
                            {
                                Services.UserDocumentName.Save(db, data.USERNAME, Request.Form["DOCUMENT_NAME"]);
                            }
                            tx.Commit();
                            result = new DBResult(true, $"User {data.USERNAME} created.");
                        }
                        else
                        {
                            tx.Rollback();
                            DeleteUploadedPhoto(data.FILE_PATH, webRootPath);
                        }
                    }

                    // Departments Handled uses its own connection, so it runs after the commit.
                    var handled = Request.Form["arrHandledDepartment"].Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
                    if (result.status && sendsPosition && handled.Count > 0)
                    {
                        try
                        {
                            Services.DocumentOrgService.SaveHandled(db, data.USERNAME, handled, GetLoginUsername());
                        }
                        catch (Exception ex)
                        {
                            result = new DBResult(true, $"User {data.USERNAME} created, but Departments Handled was not saved: {ex.Message}");
                        }
                    }

                    return Json(result);
                }
                else
                {
                    // Edit User (2026-11-27): the position is saved in the same transaction.
                    using var editTx = sendsPosition ? db.Database.BeginTransaction() : null;

                    if (data.AD_USER == "1" || (data.PASSWORD == null && data.OLD_PASSWORD == null && data.CONFIRM_PASSWORD == null))
                    {
                        result = userRepo.Update(data, GetLoginUsername(), db);
                        if (result.status)
                        {
                            ClearPengesahanPdfCache();

                            // Foto profil di header (_AdminLayout) dibaca dari session
                            // FILE_PATH yang diisi saat login - kalau user sedang edit
                            // profilnya sendiri (bukan admin edit user lain), session itu
                            // harus ikut di-refresh di sini juga, supaya foto baru
                            // langsung kelihatan di header tanpa perlu logout/login ulang.
                            if (data.USERNAME == GetLoginUsername())
                            {
                                HttpContext.Session.SetString("FILE_PATH", data.FILE_PATH ?? "");
                            }

                            // Reset Password by an administrator (checked above): no old password,
                            // a temporary one the user changes at the next login.
                            if (!string.IsNullOrEmpty(resetPassword) && !isAdUser)
                            {
                                Services.UserAccountService.ResetPassword(db, data.USERNAME, EncryptWithKey(resetPassword), mustChange, GetLoginUsername());
                                result = new DBResult(true, $"User {data.USERNAME} saved. The new password is set" + (mustChange ? " and must be changed at the next login." : "."));
                            }
                        }
                    }
                    else if (data.PASSWORD == null || data.CONFIRM_PASSWORD == null)
                    {
                        return Json(new { status = false, message = "New Password and Confirm Password must both be filled to change the password." });
                    }
                    else
                    {
                        //Encrypt to MD5 with key
                        //Old Password bisa null kalau user ini belum pernah punya password lokal
                        //(mis. baru dipindah dari AD_USER) - sp_User_UpdatePassword yang menentukan
                        //apakah Old Password wajib diverifikasi atau tidak.
                        if (data.OLD_PASSWORD != null)
                        {
                            data.OLD_PASSWORD = EncryptWithKey(data.OLD_PASSWORD);
                        }
                        data.PASSWORD = EncryptWithKey(data.PASSWORD);
                        data.CONFIRM_PASSWORD = EncryptWithKey(data.CONFIRM_PASSWORD);

                        result = userRepo.UpdatePassword(data, GetLoginUsername(), db);

                        // The temporary password has been replaced: unlock the rest of the app.
                        if (result != null && result.status
                            && string.Equals(data.USERNAME, GetLoginUsername(), StringComparison.OrdinalIgnoreCase))
                        {
                            Services.UserAccountService.SetMustChangePassword(db, data.USERNAME, false);
                            HttpContext.Session.Remove(Services.UserAccountService.SessionMustChange);
                        }
                    }

                    if (sendsPosition)
                    {
                        if (result != null && result.status)
                        {
                            DBResult positionResult = SavePositionFromForm(data.USERNAME);
                            if (!positionResult.status)
                            {
                                editTx.Rollback();
                                return Json(positionResult);
                            }
                        }
                        if (result != null && result.status) editTx.Commit(); else editTx.Rollback();

                        if (result != null && result.status)
                        {
                            try
                            {
                                Services.DocumentOrgService.SaveHandled(db, data.USERNAME,
                                    Request.Form["arrHandledDepartment"].Where(x => !string.IsNullOrWhiteSpace(x)).ToList(), GetLoginUsername());
                            }
                            catch (Exception ex)
                            {
                                result = new DBResult(true, $"User {data.USERNAME} saved, but Departments Handled was not saved: {ex.Message}");
                            }
                        }
                    }
                }

                // Name on Documents: only the User Management form sends it (the Profile page
                // does not, and must not clear it).
                if (result != null && result.status && data != null && Request.Form.ContainsKey("DOCUMENT_NAME"))
                {
                    Services.UserDocumentName.Save(db, data.USERNAME, Request.Form["DOCUMENT_NAME"]);
                    ClearPengesahanPdfCache();
                }

                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult Delete(User data)
        {
            JsonResult denied = DenyWithoutFunction("USER-DELETE");
            if (denied != null)
            {
                return denied;
            }

            try
            {
                if (data.USERNAME == GetLoginUsername())
                {
                    return Json(new { status = false, message = "You cannot delete your own account." });
                }

                DBResult result = userRepo.Delete(data, GetLoginUsername(), db);
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult Restore(User data)
        {
            JsonResult denied = DenyWithoutFunction("USER-RESTORE");
            if (denied != null)
            {
                return denied;
            }

            try
            {
                DBResult result = userRepo.Restore(data, GetLoginUsername(), db);
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // Email notification per user (2026-12-08), administrators only: Profile cannot change it,
        // so an approver cannot silence their own approval requests.
        [HttpPost]
        public JsonResult SetEmailEnabled(string username, bool enabled)
        {
            JsonResult denied = DenyWithoutFunction("USER-EDIT");
            if (denied != null)
            {
                return denied;
            }

            try
            {
                if (!Services.NotificationRecipientService.SetEmailEnabled(db, username, enabled, GetLoginUsername()))
                {
                    return Json(new { status = false, message = "User not found or inactive." });
                }
                return Json(new { status = true, message = $"Email notification for {username} turned {(enabled ? "on" : "off")}." });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // Richer version of GetByKey (adds SIGNATURE_PATH) for the redesigned Profile
        // page - GetByKey above stays untouched for the admin User Management grid.
        public JsonResult GetProfileDetail(User data)
        {
            // Own profile, or a role with User Management (2026-11-11): any login user could
            // read the email and phone of every other user.
            bool self = string.Equals((data?.USERNAME ?? "").Trim(), (GetLoginUsername() ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
            if (!self && !RequireMenuAttribute.HasMenu(HttpContext, "/User/Index"))
            {
                return Json(new { status = false, message = "You are not authorized to perform this action." });
            }

            try
            {
                UserProfileDetail result = userRepo.GetProfileDetail(data, db);
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // Independent of AddEditAsync's own (avatar) file handling - reads the upload by
        // form field name rather than position, so it can't collide with an avatar file
        // sent in the same or a different request.
        [HttpPost]
        public async Task<JsonResult> UploadSignatureAsync(UserProfileDetail data)
        {
            JsonResult denied = DenyUnlessSelfOrFunction(data.USERNAME, "USER-EDIT");
            if (denied != null)
            {
                return denied;
            }

            string folderName = "/Upload/";
            string webRootPath = Environment.WebRootPath;

            try
            {
                if (Request.Form.Files.Count == 0)
                {
                    return Json(new { status = false, message = "No signature file uploaded." });
                }

                IFormFile file = Request.Form.Files[0];
                string extension = Path.GetExtension(file.FileName).ToLower();
                if (extension != ".jpg" && extension != ".jpeg" && extension != ".png")
                {
                    return Json(new { status = false, message = "Only JPG and PNG files are allowed." });
                }
                if (file.Length > 2 * 1024 * 1024)
                {
                    return Json(new { status = false, message = "Signature file must be 2 MB or smaller." });
                }

                // Look up the current signature path server-side (rather than trusting a
                // client-supplied value) so the old file gets cleaned up on replacement.
                UserProfileDetail existing = userRepo.GetProfileDetail(new User { USERNAME = data.USERNAME }, db);

                MSystem mSystem = mSystemRepo.GetByKey(new MSystem { SYSTEM_TYPE = "UPLOAD_FOLDER", SYSTEM_CODE = "USER" }, db);
                string path = folderName + mSystem.SYSTEM_VALUE.Trim();
                string pathSave = DMS.Services.UploadPath.Root + folderName + mSystem.SYSTEM_VALUE.Trim();
                if (!Directory.Exists(pathSave))
                {
                    Directory.CreateDirectory(pathSave);
                }

                if (existing?.SIGNATURE_PATH != null)
                {
                    string pathCheck = Services.UploadPath.Resolve(webRootPath, existing.SIGNATURE_PATH);
                    if (System.IO.File.Exists(pathCheck))
                    {
                        System.IO.File.Delete(pathCheck);
                    }
                }

                // a name no other upload has: two users saving a signature in the same clock tick
                // used to get the same Signature-<time> file (UploadPath.CreateUniqueFile, 2026-11-21)
                string fileName;
                using (var stream = DMS.Services.UploadPath.CreateUniqueFile(pathSave, "Signature", extension, out fileName))
                {
                    await file.CopyToAsync(stream);
                }

                data.SIGNATURE_PATH = path + fileName;
                DBResult result = userRepo.UpdateSignature(data, GetLoginUsername(), db);
                if (result.status)
                {
                    ClearPengesahanPdfCache();
                }
                return Json(new { status = result.status, message = result.message, filePath = data.SIGNATURE_PATH });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult DeleteSignature(UserProfileDetail data)
        {
            JsonResult denied = DenyUnlessSelfOrFunction(data.USERNAME, "USER-EDIT");
            if (denied != null)
            {
                return denied;
            }

            string webRootPath = Environment.WebRootPath;
            try
            {
                if (data.SIGNATURE_PATH != null)
                {
                    string pathCheck = Services.UploadPath.Resolve(webRootPath, data.SIGNATURE_PATH);
                    if (System.IO.File.Exists(pathCheck))
                    {
                        System.IO.File.Delete(pathCheck);
                    }
                }

                data.SIGNATURE_PATH = null;
                DBResult result = userRepo.UpdateSignature(data, GetLoginUsername(), db);
                if (result.status)
                {
                    ClearPengesahanPdfCache();
                }
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult DeleteAttachment(User data)
        {
            JsonResult denied = DenyWithoutFunction("USER-EDIT");
            if (denied != null)
            {
                return denied;
            }

            DBResult result = null;
            string webRootPath = Environment.WebRootPath;
            try
            {
                if (data.FILE_PATH != null)
                {
                    string pathCheck = Services.UploadPath.Resolve(webRootPath, data.FILE_PATH);
                    //Delete File
                    if (System.IO.File.Exists(pathCheck))
                    {
                        System.IO.File.Delete(pathCheck);
                    }
                    result = userRepo.RemoveAttachment(data, GetLoginUsername(), db);
                }
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public IActionResult DownloadAttachment(string path)
        {
            IActionResult fileDenied = FileAccessDenied(db, path);
            if (fileDenied != null) return fileDenied;

            string webRootPath = Environment.WebRootPath;
            // Hanya file di wwwroot/Upload/ATTACHMENT/ (perbaikan path traversal 2026-11-06)
            string fullPath = Services.UploadPath.Resolve(webRootPath, path);
            if (fullPath == null || !System.IO.File.Exists(fullPath)) return NotFound();
            string fileName = Path.GetFileName(fullPath);
            byte[] bytes = System.IO.File.ReadAllBytes(fullPath);

            return File(bytes, "application/force-download", fileName);
        }

        public JsonResult GetUserName(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                User oUser = new User();
                if (q != null)
                    oUser.FULL_NAME = '*' + q + '*';

                int result, pageInt;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 1;
                }

                IList<User> dataList = userRepo.Search(oUser, db, pageInt, int.Parse(pageLimit));

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.FULL_NAME, id = data.USERNAME});
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult GetUserNameByDepartmentId(string q, string pageLimit, string page, string param)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                User oUser = new User();

                if (param != "")
                    oUser.DEPARTMENT_ID = int.Parse(param);

                if (q != null)
                    oUser.FULL_NAME = '*' + q + '*';

                int result, pageInt;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 1;
                }

                IList<User> dataList = userRepo.Search(oUser, db, pageInt, int.Parse(pageLimit));

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.FULL_NAME, id = data.USERNAME });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public ActionResult Profile()
        {
            ViewData["Title"] = "User Profile";
            ViewData["Username"] = HttpContext.Session.GetInt32("USERNAME").ToString();
            ViewData["Url"] = HttpContext.Request.Path.Value;
            ViewData["MustChangePassword"] = HttpContext.Session.GetString(Services.UserAccountService.SessionMustChange) == "1";
            return View("Profile");
        }

        //User Position
        public JsonResult GetPositionNameAndPositionID(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                PositionMaster oPositionMaster = new PositionMaster();
                if (q != null)
                    oPositionMaster.POSITION_NAME = '*' + q + '*';

                int result, pageInt;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 1;
                }

                IList<PositionMaster> dataList = positionRepo.Search(oPositionMaster, db, pageInt, int.Parse(pageLimit));

                // scope = APPROVER_SCOPE: tells the form which organisation fields the position needs.
                // An appointed role (Ketua P2K3 ...) is not held through User Position but through
                // Master Data > Appointment (Management System P4, 2026-11-20), so it is not offered here.
                var list = dataList.Where(data => !string.Equals((data.APPROVER_SCOPE ?? "").Trim(), "APPOINTMENT", StringComparison.OrdinalIgnoreCase))
                    .Select(data => new
                {
                    text = data.POSITION_NAME,
                    id = data.POSITION_ID.ToString(),
                    scope = string.IsNullOrWhiteSpace(data.APPROVER_SCOPE) ? "SECTION" : data.APPROVER_SCOPE.Trim().ToUpper()
                }).ToList();
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        public JsonResult PositionGetByKey(UserPosition data)
        {
            try
            {
                UserPosition result = userRepo.PositionGetByKey(data, db);
                if (result != null)
                {
                    // Departments Handled: a PIC prepares documents for these too (2026-11-17).
                    var handled = Services.DocumentOrgService.Handled(db, data.USERNAME);
                    if (result.POSITION_ID == 5) //if Position EO
                    {
                        IList<UserPosition> listResult = userRepo.SearchPosition(data, db, null, null);

                        return Json(new { status = true, data = listResult, mode = "multiple", handled });
                    }
                    else
                    {
                        return Json(new { status = true, data = result, mode = "normal", handled });
                    }
                }
                else
                {
                    return Json(new { status = true, data = result, mode = "normal", handled = Services.DocumentOrgService.Handled(db, data.USERNAME) });
                }
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }


        [HttpPost]
        public JsonResult AddEditPosition(string screenMode, UserPosition data, List<string> arrDivision, List<string> arrHandledDepartment)
        {
            JsonResult denied = DenyWithoutFunction("USER-POSITION");
            if (denied != null)
            {
                return denied;
            }

            try
            {
                if (data.POSITION_ID == 5 && (arrDivision == null || arrDivision.Count == 0))
                {
                    return Json(new { status = false, message = "Division Cannot be null" });
                }
                DBResult result = SavePosition(data, arrDivision);

                // Departments Handled (PIC), saved with the position (2026-11-17).
                if (result != null && result.status)
                {
                    Services.DocumentOrgService.SaveHandled(db, data.USERNAME, arrHandledDepartment, GetLoginUsername());
                }

                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Position of a user: one row, or one row per division for an Executive Officer (5).
        /// Shared by the Position dialog and New User (2026-11-26). Runs inside the caller's
        /// transaction, if any.
        /// </summary>
        DBResult SavePosition(UserPosition data, List<string> arrDivision)
        {
            if (data.POSITION_ID == 5)
            {
                if (arrDivision == null || arrDivision.Count == 0)
                {
                    return new DBResult(false, "Division Cannot be null");
                }
                DBResult result = userRepo.DeletePosition(data, GetLoginUsername(), db);
                foreach (string division in arrDivision)
                {
                    data.DIVISION = division;
                    result = userRepo.InsertUpdatePosition(data, GetLoginUsername(), db);
                    if (!result.status) return result;
                }
                return result;
            }
            return userRepo.InsertUpdatePosition(data, GetLoginUsername(), db);
        }

        /// <summary>Position fields posted by the New / Edit User form.</summary>
        DBResult SavePositionFromForm(string username)
        {
            UserPosition position = new UserPosition
            {
                USERNAME = username,
                POSITION_ID = int.TryParse(Request.Form["POSITION_ID"].FirstOrDefault(), out int positionId) ? positionId : (int?)null,
                DIVISION = Request.Form["DIVISION"].FirstOrDefault(),
                DEPARTMENT_ID = int.TryParse(Request.Form["DEPARTMENT_ID"].FirstOrDefault(), out int departmentId) ? departmentId : (int?)null,
                SECTION_ID = int.TryParse(Request.Form["SECTION_ID"].FirstOrDefault(), out int sectionId) ? sectionId : (int?)null,
            };
            DBResult result = SavePosition(position, Request.Form["arrDivision"].Where(x => !string.IsNullOrWhiteSpace(x)).ToList());
            return result.status ? result
                : new DBResult(false, "Position: " + result.message?.Replace("ERROR :", "").Replace("ERROR:", "").Trim());
        }

        /// <summary>The photo uploaded with a New User that was then not saved.</summary>
        void DeleteUploadedPhoto(string filePath, string webRootPath)
        {
            if (string.IsNullOrEmpty(filePath) || Request.Form.Files.Count == 0) return;
            try
            {
                string full = Services.UploadPath.Resolve(webRootPath, filePath);
                if (full != null && System.IO.File.Exists(full)) System.IO.File.Delete(full);
            }
            catch
            {
                // best effort
            }
        }

        /// <summary>Live check while typing in New / Edit User: Username or Reg No already in use.</summary>
        [HttpGet]
        public JsonResult CheckUnique(string field, string value, string username)
        {
            if (DenyWithoutFunction("USER-ADD") != null)
            {
                JsonResult denied = DenyWithoutFunction("USER-EDIT");
                if (denied != null) return denied;
            }
            try
            {
                return Json(new { status = true, message = Services.UserAccountService.Taken(db, field, value, username) });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

    }
}
