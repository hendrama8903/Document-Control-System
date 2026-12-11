using System;
using System.Collections.Generic;
using System.Linq;
using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// New User redesign (2026-11-26): password rules, the "change at first login" flag
    /// (TB_M_USER.MUST_CHANGE_PASSWORD), uniqueness checks and role descriptions.
    /// </summary>
    public static class UserAccountService
    {
        public const int PasswordMinLength = 8;
        public const string SessionMustChange = "MUST_CHANGE_PASSWORD";

        /// <summary>Null when the password is acceptable, otherwise the message to show.</summary>
        public static string CheckPassword(string password)
        {
            if (string.IsNullOrEmpty(password)) return "Password is required.";
            if (password.Length < PasswordMinLength || !password.Any(char.IsLetter) || !password.Any(char.IsDigit))
                return $"Password must be at least {PasswordMinLength} characters and contain letters and numbers.";
            return null;
        }

        public static bool MustChangePassword(DBContext db, string username)
        {
            if (string.IsNullOrWhiteSpace(username)) return false;
            object value = OrgChangeService.Scalar(db,
                "SELECT MUST_CHANGE_PASSWORD FROM TB_M_USER WHERE USERNAME = @u",
                ("@u", username.Trim()));
            return value is bool b && b;
        }

        public static void SetMustChangePassword(DBContext db, string username, bool value)
        {
            OrgChangeService.Execute(db,
                "UPDATE TB_M_USER SET MUST_CHANGE_PASSWORD = @v WHERE USERNAME = @u",
                ("@v", value), ("@u", username.Trim()));
        }

        /// <summary>An administrator sets a new password without knowing the old one.</summary>
        public static void ResetPassword(DBContext db, string username, string encryptedPassword, bool mustChange, string loginUser)
        {
            OrgChangeService.Execute(db,
                "UPDATE TB_M_USER SET PASSWORD = @p, MUST_CHANGE_PASSWORD = @m, CHANGED_BY = @by, CHANGED_DT = GETDATE() WHERE USERNAME = @u",
                ("@p", encryptedPassword), ("@m", mustChange), ("@by", loginUser), ("@u", username.Trim()));
        }

        /// <summary>
        /// Username or Reg No already used by an active user (other than <paramref name="exceptUsername"/>).
        /// Returns the message to show, or null when free.
        /// </summary>
        public static string Taken(DBContext db, string field, string value, string exceptUsername)
        {
            value = (value ?? "").Trim();
            if (value.Length == 0) return null;

            string column = string.Equals(field, "REG_NO", StringComparison.OrdinalIgnoreCase) ? "REG_NO" : "USERNAME";
            var rows = OrgChangeService.Query(db,
                $"SELECT TOP 1 USERNAME, FULL_NAME FROM TB_M_USER WHERE {column} = @v AND ISNULL(DELETE_FLAG, '0') = '0' AND USERNAME <> @x",
                ("@v", value), ("@x", (exceptUsername ?? "").Trim()));
            if (rows.Count == 0) return null;

            string who = $"{rows[0]["USERNAME"]}{(rows[0]["FULL_NAME"] != null ? " (" + rows[0]["FULL_NAME"] + ")" : "")}";
            return column == "REG_NO"
                ? $"Reg No {value} is already used by {who}."
                : $"Username {value} is already used by {who}.";
        }

        public static Dictionary<string, string> RoleDescriptions(DBContext db)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in OrgChangeService.Query(db, "SELECT ROLE_ID, ROLE_DESC FROM TB_M_ROLE"))
            {
                string id = row["ROLE_ID"]?.ToString();
                if (id != null) result[id] = row["ROLE_DESC"]?.ToString() ?? "";
            }
            return result;
        }
    }
}
