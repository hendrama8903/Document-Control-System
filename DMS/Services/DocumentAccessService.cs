using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using DMS.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DMS.Services
{
    /// <summary>
    /// Who may open an uploaded file (request Hendra 2026-11-10). Used by every endpoint that
    /// serves a document file and by the /Upload middleware, so the rule matches the document
    /// search. The rule itself lives in SQL: dbo.fn_Document_CanView / sp_DocumentFile_CanView
    /// (SQL/DocumentAccess_Migration.sql).
    /// </summary>
    public static class DocumentAccessService
    {
        public enum Access { Allowed, NotLoggedIn, Denied }

        public const string DeniedMessage = "You do not have access to this document.";

        // TEMP_<file name>.pdf, the per-request stamped copies TEMP_<file name>_view_<guid>.pdf /
        // _print_<guid>.pdf (PreviewFileService, 2026-11-21), and the shared copies of before that
        // (_wm, _print_wm, _x<n> - the print copies had no match, so only Document Control got them)
        static readonly Regex TempPdf = new Regex(
            @"^TEMP_(?<name>.+?)((_view|_print)_[0-9a-f]{32}|_print_wm(_x\d+)?|_wm|_x\d+)?\.pdf$", RegexOptions.IgnoreCase);

        /// <summary>Access to a file by its path relative to wwwroot, e.g. /Upload/ATTACHMENT/DOCUMENT_TRANSACTION/x.xlsx.</summary>
        public static Access CheckFile(HttpContext http, DBContext db, string relativePath)
        {
            string username = http.Session.GetString("USERNAME");
            if (string.IsNullOrEmpty(username)) return Access.NotLoggedIn;

            string path = "/" + (relativePath ?? "").Replace('\\', '/').TrimStart('/');
            string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

            // /document/... (templates, print forms): any logged-in user
            if (parts.Length > 0 && parts[0].Equals("document", StringComparison.OrdinalIgnoreCase)) return Access.Allowed;

            // /Upload/ATTACHMENT/<FOLDER>/<file>
            if (parts.Length < 4 || !parts[0].Equals("Upload", StringComparison.OrdinalIgnoreCase)
                || !parts[1].Equals("ATTACHMENT", StringComparison.OrdinalIgnoreCase))
                return IsDocumentControl(db, username) ? Access.Allowed : Access.Denied;

            string folder = parts[2].ToUpperInvariant();
            string fileName = parts[parts.Length - 1];

            switch (folder)
            {
                case "DOCUMENT_TEMP":
                    Match m = TempPdf.Match(fileName);
                    return m.Success && CanViewFile(db, username, null, m.Groups["name"].Value) ? Access.Allowed : Access.Denied;

                case "USER":
                    // Signature images: owner, or a role that may edit users. Other files
                    // (profile photos) are visible to every logged-in user.
                    if (fileName.StartsWith("Signature-", StringComparison.OrdinalIgnoreCase))
                        return IsOwnSignature(db, username, path) || HasFunction(http, "USER-EDIT") ? Access.Allowed : Access.Denied;
                    return Access.Allowed;

                case "DOCUMENT_MASTER":
                    return Access.Allowed;

                default:   // DOCUMENT_TRANSACTION, EXTERNAL_DOCUMENT, anything else
                    return CanViewFile(db, username, path, null) ? Access.Allowed : Access.Denied;
            }
        }

        /// <summary>
        /// Static access to /Upload: the view rule of <see cref="CheckFile"/>, plus the source rule
        /// for document files. The source file (usually Excel) carries no stamps and can be edited,
        /// so only the creator and Document Control get it directly; everyone else gets the
        /// stamped PDF through ViewAttachment / DownloadAttachment (ISO 9001 7.5.3, 2026-11-10).
        /// </summary>
        public static Access CheckStaticFile(HttpContext http, DBContext db, string relativePath)
        {
            Access access = CheckFile(http, db, relativePath);
            if (access != Access.Allowed) return access;

            string path = "/" + (relativePath ?? "").Replace('\\', '/').TrimStart('/');
            // HR memos of Organization Change (2026-11-19): only through OrgChangeController.Attachment (menu check)
            if (path.StartsWith("/Upload/ATTACHMENT/ORG_CHANGE/", StringComparison.OrdinalIgnoreCase))
                return Access.Denied;
            if (!path.StartsWith("/Upload/ATTACHMENT/DOCUMENT_TRANSACTION/", StringComparison.OrdinalIgnoreCase))
                return Access.Allowed;

            string username = http.Session.GetString("USERNAME");
            return CanDownloadSource(db, username, FindDocumentByFile(db, path)) ? Access.Allowed : Access.Denied;
        }

        /// <summary>The document (current or history revision) a file path belongs to, or null.</summary>
        public static int? FindDocumentByFile(DBContext db, string filePath) =>
            Scalar(db, @"SELECT TOP 1 ID FROM (
                    SELECT DOCUMENT_TRANSACTION_ID AS ID, 0 AS SRC FROM dbo.TB_R_DOCUMENT WHERE FILE_PATH = @P
                    UNION ALL
                    SELECT DOCUMENT_TRANSACTION_ID, 1 FROM dbo.TB_R_DOCUMENT_HISTORY WHERE FILE_PATH = @P
                ) X ORDER BY SRC", ("@P", filePath)) is int id ? id : null;

        /// <summary>
        /// Brought in by Legacy Document Import: SOURCE = 'MIGRATION' and never approved in the
        /// system. Its file is a scan of the paper MASTER with the MASTER stamp already on it, so
        /// the system adds no second MASTER stamp; the copy stamps (CONTROLLED / UNCONTROLLED)
        /// still apply (decided with QMS, Hendra 2026-11-13). A revision made in the system later
        /// has an APPROVAL_ID, so it is a normal document.
        /// </summary>
        public static bool IsMigrated(DBContext db, int? documentTransactionId) =>
            documentTransactionId != null
            && Scalar(db, @"SELECT CAST(CASE WHEN EXISTS (
                    SELECT 1 FROM dbo.TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @T AND SOURCE = 'MIGRATION' AND APPROVAL_ID IS NULL
                    UNION ALL
                    SELECT 1 FROM dbo.TB_R_DOCUMENT_HISTORY WHERE DOCUMENT_TRANSACTION_ID = @T AND SOURCE = 'MIGRATION' AND APPROVAL_ID IS NULL
                ) THEN 1 ELSE 0 END AS BIT)", ("@T", documentTransactionId)) is bool b && b;

        /// <summary>
        /// May the user take the unstamped source file: Document Control / admin, or the creator
        /// of the document. A file that belongs to no document: Document Control only.
        /// </summary>
        public static bool CanDownloadSource(DBContext db, string username, int? documentTransactionId)
        {
            if (string.IsNullOrEmpty(username)) return false;
            if (IsDocumentControlFor(db, username, documentTransactionId)) return true;
            if (documentTransactionId == null) return false;
            return Scalar(db, @"SELECT CAST(CASE WHEN EXISTS (
                    SELECT 1 FROM dbo.TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @T AND (DOCUMENT_CREATOR = @U OR CREATED_BY = @U)
                    UNION ALL
                    SELECT 1 FROM dbo.TB_R_DOCUMENT_HISTORY WHERE DOCUMENT_TRANSACTION_ID = @T AND (DOCUMENT_CREATOR = @U OR CREATED_BY = @U)
                ) THEN 1 ELSE 0 END AS BIT)", ("@U", username), ("@T", documentTransactionId)) is bool b && b;
        }

        /// <summary>
        /// QMS has received the registration of the document: the registration row in Document
        /// Registration is Accepted, Sent or Partially Sent (2/5/6). Self-request rows
        /// (OPERATION_TYPE 2) do not count.
        /// </summary>
        public static bool IsReceivedByQms(DBContext db, int? documentTransactionId) =>
            documentTransactionId != null
            && Scalar(db, @"SELECT CAST(CASE WHEN EXISTS (
                    SELECT 1 FROM dbo.TB_R_CTRL_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @T
                    AND ISNULL(OPERATION_TYPE, 1) = 1 AND ISNULL(DELETE_FLAG, 0) = 0 AND [STATUS] IN ('2', '5', '6')
                ) THEN 1 ELSE 0 END AS BIT)", ("@T", documentTransactionId)) is bool b && b;

        /// <summary>The document has been sent to one of the user's departments (dbo.fn_User_RecipientDepartments).</summary>
        public static bool IsDistributedToUser(DBContext db, string username, int? documentTransactionId) =>
            !string.IsNullOrEmpty(username) && documentTransactionId != null
            && Scalar(db, @"SELECT CAST(CASE WHEN EXISTS (
                    SELECT 1 FROM dbo.fn_User_RecipientDepartments(@U, @T)
                ) THEN 1 ELSE 0 END AS BIT)", ("@U", username), ("@T", documentTransactionId)) is bool b && b;

        public const string ReferenceOnlyMessage = "You can read this document through Reference Access, which is view only. Download and print are not available; ask Document Control if you need a copy.";

        /// <summary>
        /// The user sees the document only through Reference Access (dbo.fn_Document_AccessReason
        /// = 5, request Hendra 2026-11-18): read in the preview, never downloaded or printed.
        /// Any other right to the document (creator, approver, distribution, own division,
        /// Document Control) comes first, so those users are not limited by this.
        /// </summary>
        public static bool IsReferenceOnly(DBContext db, string username, int? documentTransactionId) =>
            !string.IsNullOrEmpty(username) && documentTransactionId != null
            && Scalar(db, "SELECT dbo.fn_Document_AccessReason(@U, @T)", ("@U", username), ("@T", documentTransactionId)) is byte reason
            && reason == 5;

        /// <summary><see cref="IsReferenceOnly"/> for a file path; the document is looked up from the path, not from the browser.</summary>
        public static bool IsReferenceOnlyFile(DBContext db, string username, string filePath) =>
            !string.IsNullOrEmpty(filePath) && IsReferenceOnly(db, username, FindDocumentByFile(db, filePath));

        public static bool HasFunction(HttpContext http, string functionId) =>
            (http.Session.GetString("functionList") ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Contains(functionId);

        static bool CanViewFile(DBContext db, string username, string filePath, string baseName)
        {
            using DbCommand command = Command(db, "[dbo].[sp_DocumentFile_CanView]", CommandType.StoredProcedure, out bool wasClosed);
            try
            {
                command.Parameters.Add(new SqlParameter("@USERNAME", username));
                command.Parameters.Add(new SqlParameter("@FILE_PATH", (object)filePath ?? DBNull.Value));
                command.Parameters.Add(new SqlParameter("@BASE_NAME", (object)baseName ?? DBNull.Value));
                using var r = command.ExecuteReader();
                return r.Read() && Convert.ToBoolean(r["CAN_VIEW"]);
            }
            finally
            {
                if (wasClosed) command.Connection.Close();
            }
        }

        public static bool IsDocumentControl(DBContext db, string username) =>
            Scalar(db, "SELECT dbo.fn_User_IsDocumentControl(@U)", ("@U", username)) is bool b && b;

        /// <summary>
        /// Document Control of THIS document's management system (IMS tahap 2, 2026-11-19):
        /// QA for QMS, SHE for K3L, ... (fn_User_IsDocumentControlFor). Revision rows in the history
        /// count too. Unknown document: the plain IsDocumentControl.
        /// </summary>
        public static bool IsDocumentControlFor(DBContext db, string username, int? documentTransactionId)
        {
            if (string.IsNullOrEmpty(username)) return false;
            if (documentTransactionId == null) return IsDocumentControl(db, username);
            return Scalar(db, @"SELECT dbo.fn_User_IsDocumentControlFor(@U, COALESCE(
                    (SELECT TOP 1 MGMT_SYSTEM FROM dbo.TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @T),
                    (SELECT TOP 1 MGMT_SYSTEM FROM dbo.TB_R_DOCUMENT_HISTORY WHERE DOCUMENT_TRANSACTION_ID = @T)))",
                ("@U", username), ("@T", documentTransactionId)) is bool b && b;
        }

        /// <summary>Active users that are Document Control of the document's system (who gets its notifications).</summary>
        public static HashSet<string> DocumentControlUsernamesFor(DBContext db, int? documentTransactionId) =>
            new HashSet<string>(OrgChangeService.Query(db, @"
                DECLARE @S VARCHAR(10) = COALESCE(
                    (SELECT TOP 1 MGMT_SYSTEM FROM dbo.TB_R_DOCUMENT WHERE DOCUMENT_TRANSACTION_ID = @T),
                    (SELECT TOP 1 MGMT_SYSTEM FROM dbo.TB_R_DOCUMENT_HISTORY WHERE DOCUMENT_TRANSACTION_ID = @T));
                SELECT USERNAME FROM dbo.TB_M_USER
                WHERE ISNULL(DELETE_FLAG, 0) = 0 AND dbo.fn_User_IsDocumentControlFor(USERNAME, @S) = 1
                  -- admins see everything but were never on these mails unless listed as controller
                  AND (ISNULL(ROLE_ID, '') <> 'DMS-ADMIN' OR EXISTS (SELECT 1 FROM dbo.TB_M_MGMT_SYSTEM_USER X
                       WHERE X.USERNAME = TB_M_USER.USERNAME AND X.USER_ROLE = 'CONTROLLER' AND X.MGMT_SYSTEM_CODE = ISNULL(@S, 'QMS')))",
                ("@T", (object)documentTransactionId ?? DBNull.Value))
                .Select(r => r["USERNAME"] as string), StringComparer.OrdinalIgnoreCase);

        /// <summary>Document Control of the system of the document with this number (notifications).</summary>
        public static bool IsDocumentControlForCode(DBContext db, string username, string documentCode) =>
            !string.IsNullOrEmpty(username) && Scalar(db, @"SELECT dbo.fn_User_IsDocumentControlFor(@U,
                    (SELECT TOP 1 MGMT_SYSTEM FROM dbo.TB_R_DOCUMENT WHERE DOCUMENT_CODE = @C AND ISNULL(DELETE_FLAG, 0) = 0 ORDER BY REVISION DESC))",
                ("@U", username), ("@C", documentCode ?? "")) is bool b && b;

        static bool IsOwnSignature(DBContext db, string username, string path) =>
            Scalar(db, "SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM dbo.TB_M_USER WHERE USERNAME = @U AND SIGNATURE_PATH = @P) THEN 1 ELSE 0 END AS BIT)",
                ("@U", username), ("@P", path)) is bool b && b;

        static object Scalar(DBContext db, string sql, params (string name, object value)[] parameters)
        {
            using DbCommand command = Command(db, sql, CommandType.Text, out bool wasClosed);
            try
            {
                foreach (var (name, value) in parameters) command.Parameters.Add(new SqlParameter(name, value ?? DBNull.Value));
                object result = command.ExecuteScalar();
                return result == DBNull.Value ? null : result;
            }
            finally
            {
                if (wasClosed) command.Connection.Close();
            }
        }

        static DbCommand Command(DBContext db, string text, CommandType type, out bool wasClosed)
        {
            var connection = db.Database.GetDbConnection();
            wasClosed = connection.State != ConnectionState.Open;
            if (wasClosed) connection.Open();
            var command = connection.CreateCommand();
            command.CommandText = text;
            command.CommandType = type;
            var transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            if (transaction != null) command.Transaction = transaction;
            return command;
        }
    }
}
