using DMS.Common.Controllers;
using DMS.Models;
using DMS.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace DMS.Controllers
{
    /// <summary>
    /// Target of the QR code printed in a signature box (signing method QR, request Hendra
    /// 2026-11-09). Login is required; after login the user returns to this page.
    /// </summary>
    public class VerifyController : BaseController
    {
        private readonly DBContext db;
        private readonly IWebHostEnvironment environment;

        public VerifyController(DBContext db, IWebHostEnvironment environment)
        {
            this.db = db;
            this.environment = environment;
        }

        public class SignatureInfo
        {
            public string Kind { get; set; }
            public string SignerName { get; set; }
            public string SignerPosition { get; set; }
            public DateTime SignedDt { get; set; }
            public string RecordedHash { get; set; }
            public string DocumentCode { get; set; }
            public string DocumentTitle { get; set; }
            public string Revision { get; set; }
            public string DepartmentName { get; set; }
            public string FilePath { get; set; }
            public bool IsCurrentRevision { get; set; }
            public string FileCheck { get; set; }   // MATCH | CHANGED | UNKNOWN
        }

        /// <summary>
        /// Verify Document menu (request Hendra 2026-11-10): read the QR of a signature box without
        /// a phone - paste the link or code, upload an image or PDF, or scan with a webcam. The QR
        /// is decoded in the browser (lib/jsqr) and leads to <see cref="Signature"/>. Open to every
        /// logged-in user.
        /// </summary>
        public IActionResult Index()
        {
            if (GetLoginUsername() == null) return Redirect("/Auth/Login?param=" + Uri.EscapeDataString("/Verify/Index"));
            ViewData["Title"] = "Verify Document";
            return View();
        }

        /// <summary>Signer of each code read from one file, so Verify Document can list them by name.</summary>
        [HttpPost]
        public JsonResult Lookup(string[] ids)
        {
            if (GetLoginUsername() == null) return Json(new { status = false, message = "Session expired. Log in again." });
            var rows = (ids ?? Array.Empty<string>())
                .Where(id => System.Text.RegularExpressions.Regex.IsMatch(id ?? "", "^[0-9a-fA-F]{32}$"))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(50)
                .Select(id => new { id, info = Load(id) })
                .Select(x => new
                {
                    x.id,
                    found = x.info != null,
                    signer = x.info?.SignerName,
                    position = x.info?.SignerPosition,
                    documentCode = x.info?.DocumentCode,
                })
                .ToList();
            return Json(new { status = true, data = rows });
        }

        public IActionResult Signature(string id)
        {
            if (GetLoginUsername() == null)
                return Redirect("/Auth/Login?param=" + Uri.EscapeDataString("/Verify/Signature/" + (id ?? "")));

            ViewData["Title"] = "Signature Verification";
            SignatureInfo info = System.Text.RegularExpressions.Regex.IsMatch(id ?? "", "^[0-9a-fA-F]{32}$") ? Load(id) : null;
            if (info != null)
            {
                string full = UploadPath.Resolve(environment.WebRootPath, info.FilePath);
                string currentHash = SignatureService.FileHash(full);
                info.FileCheck = info.RecordedHash == null || currentHash == null ? "UNKNOWN"
                    : string.Equals(info.RecordedHash, currentHash, StringComparison.OrdinalIgnoreCase) ? "MATCH" : "CHANGED";
            }
            return View(info);
        }

        // ---------- Document QR code (request Hendra 2026-11-27, Services/DocumentQrService) ----------

        public class DocumentScanInfo
        {
            public string No { get; set; }
            public int? Revision { get; set; }
            public int? CopyNo { get; set; }
            public bool Found { get; set; }
            public string Title { get; set; }
            public string Department { get; set; }
            public string System { get; set; }
            public string StatusCode { get; set; }
            public string StatusName { get; set; }
            public DateTime? DocumentDate { get; set; }
            public bool IsLive { get; set; }            // still in TB_R_DOCUMENT (not moved to history)
            public int? CurrentRevision { get; set; }   // highest approved / effective revision
            public string RenumberedTo { get; set; }    // the number this document continues under (Organization Change)
            // controlled copy
            public bool CopyFound { get; set; }
            public string CopyRecipient { get; set; }
            public string CopyIssuedBy { get; set; }
            public DateTime? CopyIssuedDt { get; set; }
            public string CopyWithdrawnBy { get; set; }
            public DateTime? CopyWithdrawnDt { get; set; }
            public string CopyWithdrawNote { get; set; }
            public List<(string Kind, string Name, string Position, DateTime SignedDt)> Signatures { get; set; } = new();

            // OK = current revision | OBSOLETE | DRAFT (not approved yet) | INVALID (rejected / deleted) | NOTFOUND
            public string Verdict { get; set; }
        }

        static readonly string[] EffectiveStatuses = { "1", "5", "6" };

        /// <summary>
        /// Opened by scanning the QR printed on a document page (or typed by a USB scanner into the
        /// search box): is this revision the current one, and is this numbered copy still in
        /// circulation. Login required. The document itself opens through Search, which applies the
        /// usual right to view.
        /// </summary>
        public IActionResult Doc(string no, int? rev, int? copy)
        {
            if (GetLoginUsername() == null)
                return Redirect("/Auth/Login?param=" + Uri.EscapeDataString(Request.Path + Request.QueryString));

            ViewData["Title"] = "Document Check";
            no = (no ?? "").Trim();
            var info = new DocumentScanInfo { No = no, Revision = rev, CopyNo = copy, Verdict = "NOTFOUND" };
            if (no.Length == 0 || no.Length > 255) return View(info);

            // the scanned revision (live first, else the last history row); without rev, the latest live one
            var row = OrgChangeService.Query(db, @"
                SELECT TOP 1 * FROM (
                    SELECT DOCUMENT_TRANSACTION_ID, REVISION, DOCUMENT_TRANSACTION_NAME, DEPARTMENT_NAME, MGMT_SYSTEM,
                           STATUS, DOCUMENT_DATE, 1 AS IS_LIVE, 0 AS ORD
                    FROM dbo.TB_R_DOCUMENT
                    WHERE DOCUMENT_CODE = @NO AND (@REV IS NULL OR REVISION = @REV) AND ISNULL(DELETE_FLAG, 0) = 0
                    UNION ALL
                    SELECT DOCUMENT_TRANSACTION_ID, REVISION, DOCUMENT_TRANSACTION_NAME, DEPARTMENT_NAME, MGMT_SYSTEM,
                           STATUS, DOCUMENT_DATE, 0, DOCUMENT_HISTORY_ID
                    FROM dbo.TB_R_DOCUMENT_HISTORY
                    WHERE DOCUMENT_CODE = @NO AND (@REV IS NULL OR REVISION = @REV)
                ) X ORDER BY IS_LIVE DESC, REVISION DESC, ORD DESC",
                ("@NO", no), ("@REV", (object)rev ?? DBNull.Value)).FirstOrDefault();

            var current = OrgChangeService.Scalar(db, @"
                SELECT MAX(REVISION) FROM dbo.TB_R_DOCUMENT
                WHERE DOCUMENT_CODE = @NO AND STATUS IN ('1', '5', '6') AND ISNULL(DELETE_FLAG, 0) = 0", ("@NO", no));
            info.CurrentRevision = current == null || current == DBNull.Value ? null : Convert.ToInt32(current);
            info.RenumberedTo = OrgChangeService.Scalar(db, @"
                SELECT TOP 1 DOCUMENT_CODE FROM dbo.TB_R_DOCUMENT
                WHERE PREVIOUS_DOCUMENT_CODE = @NO AND ISNULL(DELETE_FLAG, 0) = 0 ORDER BY REVISION DESC", ("@NO", no)) as string;

            if (row != null)
            {
                info.Found = true;
                info.Revision ??= row["REVISION"] == null ? null : Convert.ToInt32(row["REVISION"]);
                info.Title = row["DOCUMENT_TRANSACTION_NAME"] as string;
                info.Department = row["DEPARTMENT_NAME"] as string;
                info.System = row["MGMT_SYSTEM"] as string;
                info.StatusCode = Convert.ToString(row["STATUS"]);
                info.DocumentDate = row["DOCUMENT_DATE"] as DateTime?;
                info.IsLive = Convert.ToInt32(row["IS_LIVE"]) == 1;
                info.StatusName = OrgChangeService.Scalar(db,
                    "SELECT SYSTEM_VALUE FROM dbo.TB_M_SYSTEM WHERE SYSTEM_TYPE = 'DOC_STATUS' AND SYSTEM_CODE = @C", ("@C", info.StatusCode)) as string;

                info.Verdict = !info.IsLive || info.StatusCode == "4" || (info.CurrentRevision != null && info.Revision < info.CurrentRevision)
                        ? "OBSOLETE"
                    : EffectiveStatuses.Contains(info.StatusCode) ? "OK"
                    : info.StatusCode == "0" ? "DRAFT"
                    : "INVALID";

                foreach (var s in OrgChangeService.Query(db, @"
                    SELECT KIND, SIGNER_NAME, SIGNER_POSITION, SIGNED_DT FROM dbo.TB_R_SIGNATURE
                    WHERE DOCUMENT_TRANSACTION_ID = @ID
                    ORDER BY CASE KIND WHEN 'CREATOR' THEN 0 WHEN 'APPROVAL' THEN 1 ELSE 2 END, SIGNED_DT",
                    ("@ID", row["DOCUMENT_TRANSACTION_ID"])))
                    info.Signatures.Add((s["KIND"] as string, s["SIGNER_NAME"] as string, s["SIGNER_POSITION"] as string, Convert.ToDateTime(s["SIGNED_DT"])));
            }

            if (copy != null && info.Found)
            {
                var c = OrgChangeService.Query(db, @"
                    SELECT TOP 1 RECIPIENT, CREATED_BY, CREATED_DT, WITHDRAWN_BY, WITHDRAWN_DT, WITHDRAW_NOTE
                    FROM dbo.TB_R_DOCUMENT_EXPORT
                    WHERE DOCUMENT_CODE = @NO AND REVISION = @REV AND COPY_NO = @COPY AND PURPOSE = 'CONTROLLED'
                    ORDER BY EXPORT_ID DESC",
                    ("@NO", no), ("@REV", (object)info.Revision ?? DBNull.Value), ("@COPY", copy.Value)).FirstOrDefault();
                if (c != null)
                {
                    info.CopyFound = true;
                    info.CopyRecipient = c["RECIPIENT"] as string;
                    info.CopyIssuedBy = c["CREATED_BY"] as string;
                    info.CopyIssuedDt = c["CREATED_DT"] as DateTime?;
                    info.CopyWithdrawnBy = c["WITHDRAWN_BY"] as string;
                    info.CopyWithdrawnDt = c["WITHDRAWN_DT"] as DateTime?;
                    info.CopyWithdrawNote = c["WITHDRAW_NOTE"] as string;
                }
            }
            return View(info);
        }

        // The signed revision is either still live in TB_R_DOCUMENT, or was moved to
        // TB_R_DOCUMENT_HISTORY when a newer revision was approved.
        SignatureInfo Load(string token)
        {
            var connection = db.Database.GetDbConnection();
            bool wasClosed = connection.State != ConnectionState.Open;
            if (wasClosed) connection.Open();
            try
            {
                using var command = connection.CreateCommand();
                command.CommandText = @"
SELECT TOP 1 S.KIND, S.SIGNER_NAME, S.SIGNER_POSITION, S.SIGNED_DT, S.DOCUMENT_FILE_HASH,
       COALESCE(D.DOCUMENT_CODE, H.DOCUMENT_CODE) AS DOCUMENT_CODE,
       COALESCE(D.DOCUMENT_TRANSACTION_NAME, H.DOCUMENT_TRANSACTION_NAME) AS DOCUMENT_TITLE,
       COALESCE(D.REVISION, H.REVISION) AS REVISION,
       COALESCE(D.DEPARTMENT_NAME, H.DEPARTMENT_NAME) AS DEPARTMENT_NAME,
       COALESCE(D.FILE_PATH, H.FILE_PATH) AS FILE_PATH,
       CASE WHEN D.DOCUMENT_TRANSACTION_ID IS NOT NULL THEN 1 ELSE 0 END AS IS_CURRENT
FROM dbo.TB_R_SIGNATURE S
LEFT JOIN dbo.TB_R_DOCUMENT D ON D.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID
OUTER APPLY (SELECT TOP 1 * FROM dbo.TB_R_DOCUMENT_HISTORY X
             WHERE X.DOCUMENT_TRANSACTION_ID = S.DOCUMENT_TRANSACTION_ID
             ORDER BY X.DOCUMENT_HISTORY_ID DESC) H
WHERE S.SIGN_METHOD = 'QR' AND S.SIGN_DATA = @TOKEN";
                command.Parameters.Add(new SqlParameter("@TOKEN", token));
                using var r = command.ExecuteReader();
                if (!r.Read()) return null;
                string Str(string col) => r[col] == DBNull.Value ? null : Convert.ToString(r[col]);
                return new SignatureInfo
                {
                    Kind = Str("KIND"),
                    SignerName = Str("SIGNER_NAME"),
                    SignerPosition = Str("SIGNER_POSITION"),
                    SignedDt = Convert.ToDateTime(r["SIGNED_DT"]),
                    RecordedHash = Str("DOCUMENT_FILE_HASH"),
                    DocumentCode = Str("DOCUMENT_CODE"),
                    DocumentTitle = Str("DOCUMENT_TITLE"),
                    Revision = Str("REVISION"),
                    DepartmentName = Str("DEPARTMENT_NAME"),
                    FilePath = Str("FILE_PATH"),
                    IsCurrentRevision = Convert.ToInt32(r["IS_CURRENT"]) == 1,
                };
            }
            finally
            {
                if (wasClosed) connection.Close();
            }
        }
    }
}
