using DMS.Models;
using DMS.Models.DB;

namespace DMS.Services
{
    /// <summary>
    /// "Name on Documents" (2026-11-26): the name printed in the signature boxes of approval
    /// sheets. A user without one prints with FULL_NAME.
    /// </summary>
    public static class UserDocumentName
    {
        public const int MaxLength = 100;

        /// <summary>The stored name on documents, or null when the user has none.</summary>
        public static string Get(DBContext db, string username)
        {
            if (string.IsNullOrEmpty(username)) return null;
            object value = OrgChangeService.Scalar(db,
                "SELECT NULLIF(LTRIM(RTRIM(DOCUMENT_NAME)), '') FROM dbo.TB_M_USER WHERE USERNAME = @u", ("@u", username));
            return value == null || value is System.DBNull ? null : (string)value;
        }

        /// <summary>The name to print for this user: the name on documents, else the full name.</summary>
        public static string Of(DBContext db, User user)
        {
            if (user == null) return null;
            return Get(db, user.USERNAME) ?? user.FULL_NAME;
        }

        public static void Save(DBContext db, string username, string documentName)
        {
            documentName = TemplateMarkerService.CleanText(documentName);
            if (string.IsNullOrEmpty(documentName)) documentName = null;
            OrgChangeService.Execute(db,
                "UPDATE dbo.TB_M_USER SET DOCUMENT_NAME = @n WHERE USERNAME = @u",
                ("@n", (object)documentName ?? System.DBNull.Value), ("@u", username));
        }
    }
}
