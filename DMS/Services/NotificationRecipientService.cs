using System;
using System.Collections.Generic;
using System.Linq;
using DMS.Models;
using DMS.Models.DB;
using DMS.Models.Repo;

namespace DMS.Services
{
    /// <summary>
    /// Who is notified about what (2026-12-08). Every list holds active users, each once, including
    /// those without email: they still get the in-app notification. Send email only to users with
    /// <see cref="User.CAN_EMAIL"/>.
    /// </summary>
    public static class NotificationRecipientService
    {
        public static List<User> ForUsernames(DBContext db, params string[] usernames) =>
            WithEmailSetting(db, usernames
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(x => UserRepo.Instance.GetByKey(new User { USERNAME = x }, db))
                .Where(x => x != null)
                .ToList());

        /// <summary>The approver of a step, and the alternate of an either-of-two step.</summary>
        public static List<User> ForApprovalStep(DBContext db, ApprovalDetail step) =>
            ForUsernames(db, step.APPROVER, step.ALT_APPROVER);

        /// <summary>Document Control of the document's management system.</summary>
        public static List<User> ForDocumentControl(DBContext db, int? documentTransactionId) =>
            ForUsernames(db, DocumentAccessService.DocumentControlUsernamesFor(db, documentTransactionId).ToArray());

        /// <summary>Users placed on the division itself, not in one of its departments.</summary>
        public static List<User> ForDistributionDivision(DBContext db, string division) =>
            ForUsernames(db, UserRepo.Instance.SearchPosition(new UserPosition { DIVISION = division }, db, null, null)
                .Where(x => x.DEPARTMENT_ID == null).Select(x => x.USERNAME).ToArray());

        public static List<User> ForDistributionDepartment(DBContext db, int departmentId) =>
            ForUsernames(db, UserRepo.Instance.SearchPosition(new UserPosition { DEPARTMENT_ID = departmentId }, db, null, null)
                .Select(x => x.USERNAME).ToArray());

        /// <summary>Fills EMAIL_ENABLED, which the user stored procedures do not return.</summary>
        public static List<User> WithEmailSetting(DBContext db, List<User> users)
        {
            if (users.Count == 0) return users;
            HashSet<string> off = EmailOffUsernames(db);
            foreach (User user in users) user.EMAIL_ENABLED = !off.Contains(user.USERNAME);
            return users;
        }

        /// <summary>Users whose email notification an administrator turned off.</summary>
        public static HashSet<string> EmailOffUsernames(DBContext db) =>
            new HashSet<string>(OrgChangeService.Query(db, "SELECT USERNAME FROM dbo.TB_M_USER WHERE EMAIL_ENABLED = 0")
                .Select(r => r["USERNAME"] as string), StringComparer.OrdinalIgnoreCase);

        /// <summary>False when there is no such active user.</summary>
        public static bool SetEmailEnabled(DBContext db, string username, bool enabled, string loginUser) =>
            OrgChangeService.Execute(db,
                @"UPDATE dbo.TB_M_USER SET EMAIL_ENABLED = @e, CHANGED_BY = @by, CHANGED_DT = GETDATE()
                  WHERE USERNAME = @u AND ISNULL(DELETE_FLAG, '0') <> '1'",
                ("@e", enabled), ("@by", loginUser), ("@u", username)) > 0;
    }
}
