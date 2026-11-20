using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// Appointed approvers (Management System P4, 2026-11-20). Some approvers are not structural
    /// positions but appointed roles - Ketua P2K3, Sekretaris P2K3 in the K3L guideline
    /// (SHE/ACU-SFH-01/005). Such a position has APPROVER_SCOPE 'APPOINTMENT' in Position Master; its
    /// holder comes from TB_M_APPOINTMENT (decree number, period), and dbo.fn_WorkflowDoc_PositionHolder
    /// takes the holder valid today when a document enters approval. One holder per position at a
    /// time: periods of the same position may not overlap. SQL/ManagementSystem_P4_Appointment_Migration.sql.
    /// </summary>
    public static class AppointmentService
    {
        public const string Scope = "APPOINTMENT";

        public class Row
        {
            public int Id { get; set; }
            public int PositionId { get; set; }
            public string PositionName { get; set; }
            public string Username { get; set; }
            public string FullName { get; set; }
            public string DecreeNo { get; set; }
            public DateTime ValidFrom { get; set; }
            public DateTime? ValidTo { get; set; }
            public string Remark { get; set; }
            /// <summary>CURRENT (covers today), UPCOMING or ENDED.</summary>
            public string State { get; set; }
            public string ChangedBy { get; set; }
            public DateTime? ChangedDt { get; set; }
        }

        /// <summary>Appointed positions (Position Master, scope APPOINTMENT, not deleted).</summary>
        public static List<(int Id, string Name)> Positions(DBContext db) =>
            OrgChangeService.Query(db, @"SELECT POSITION_ID, POSITION_NAME FROM dbo.TB_M_POSITION
                WHERE APPROVER_SCOPE = 'APPOINTMENT' AND ISNULL(DELETE_FLAG, 0) = 0 ORDER BY POSITION_NAME")
            .Select(r => (Convert.ToInt32(r["POSITION_ID"]), r["POSITION_NAME"] as string)).ToList();

        public static List<Row> All(DBContext db) =>
            OrgChangeService.Query(db, @"
                SELECT A.APPOINTMENT_ID, A.POSITION_ID, P.POSITION_NAME, A.USERNAME, ISNULL(U.FULL_NAME, A.USERNAME) AS FULL_NAME,
                       A.DECREE_NO, A.VALID_FROM, A.VALID_TO, A.REMARK,
                       ISNULL(A.CHANGED_BY, A.CREATED_BY) AS CHANGED_BY, ISNULL(A.CHANGED_DT, A.CREATED_DT) AS CHANGED_DT,
                       CASE WHEN A.VALID_FROM > CAST(GETDATE() AS DATE) THEN 'UPCOMING'
                            WHEN A.VALID_TO IS NOT NULL AND A.VALID_TO < CAST(GETDATE() AS DATE) THEN 'ENDED'
                            ELSE 'CURRENT' END AS STATE
                FROM dbo.TB_M_APPOINTMENT A
                JOIN dbo.TB_M_POSITION P ON P.POSITION_ID = A.POSITION_ID
                LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = A.USERNAME
                WHERE A.DELETE_FLAG = 0
                ORDER BY P.POSITION_NAME, A.VALID_FROM DESC")
            .Select(r => new Row
            {
                Id = Convert.ToInt32(r["APPOINTMENT_ID"]),
                PositionId = Convert.ToInt32(r["POSITION_ID"]),
                PositionName = r["POSITION_NAME"] as string,
                Username = r["USERNAME"] as string,
                FullName = r["FULL_NAME"] as string,
                DecreeNo = r["DECREE_NO"] as string,
                ValidFrom = Convert.ToDateTime(r["VALID_FROM"]),
                ValidTo = r["VALID_TO"] as DateTime?,
                Remark = r["REMARK"] as string,
                State = r["STATE"] as string,
                ChangedBy = r["CHANGED_BY"] as string,
                ChangedDt = r["CHANGED_DT"] as DateTime?
            }).ToList();

        /// <summary>
        /// Saves an appointment (id 0 = new). Returns an error message, or null when saved. The
        /// position must be an appointed one, the user active, and the period may not overlap another
        /// appointment of the same position.
        /// </summary>
        public static string Save(DBContext db, int id, int positionId, string username, string decreeNo,
            DateTime validFrom, DateTime? validTo, string remark, string loginUser)
        {
            username = (username ?? "").Trim();
            if (validTo != null && validTo.Value.Date < validFrom.Date) return "Valid To cannot be before Valid From.";
            if (Convert.ToInt32(OrgChangeService.Scalar(db, @"SELECT COUNT(*) FROM dbo.TB_M_POSITION
                    WHERE POSITION_ID = @P AND APPROVER_SCOPE = 'APPOINTMENT' AND ISNULL(DELETE_FLAG, 0) = 0", ("@P", positionId))) == 0)
                return "Choose an appointed position (Position Master, scope Appointment).";
            if (Convert.ToInt32(OrgChangeService.Scalar(db, "SELECT COUNT(*) FROM dbo.TB_M_USER WHERE USERNAME = @U AND ISNULL(DELETE_FLAG, 0) = 0",
                    ("@U", username))) == 0)
                return "Choose an active user.";

            // one holder at a time: [from, to] of the same position may not meet another one
            var clash = OrgChangeService.Query(db, @"
                SELECT TOP 1 ISNULL(U.FULL_NAME, A.USERNAME) AS FULL_NAME, A.VALID_FROM, A.VALID_TO
                FROM dbo.TB_M_APPOINTMENT A LEFT JOIN dbo.TB_M_USER U ON U.USERNAME = A.USERNAME
                WHERE A.DELETE_FLAG = 0 AND A.POSITION_ID = @P AND A.APPOINTMENT_ID <> @I
                  AND A.VALID_FROM <= ISNULL(@TO, '9999-12-31') AND ISNULL(A.VALID_TO, '9999-12-31') >= @FROM",
                ("@P", positionId), ("@I", id), ("@FROM", validFrom.Date), ("@TO", (object)validTo?.Date ?? DBNull.Value)).FirstOrDefault();
            if (clash != null)
                return "This period overlaps the appointment of " + clash["FULL_NAME"] + " ("
                    + Convert.ToDateTime(clash["VALID_FROM"]).ToString("dd MMM yyyy") + " - "
                    + (clash["VALID_TO"] is DateTime t ? t.ToString("dd MMM yyyy") : "open") + "). End that one first.";

            object Blank(string s) => string.IsNullOrWhiteSpace(s) ? DBNull.Value : s.Trim();
            if (id == 0)
                OrgChangeService.Execute(db, @"INSERT INTO dbo.TB_M_APPOINTMENT
                    (POSITION_ID, USERNAME, DECREE_NO, VALID_FROM, VALID_TO, REMARK, DELETE_FLAG, CREATED_BY, CREATED_DT)
                    VALUES (@P, @U, @D, @FROM, @TO, @R, 0, @L, GETDATE())",
                    ("@P", positionId), ("@U", username), ("@D", Blank(decreeNo)), ("@FROM", validFrom.Date),
                    ("@TO", (object)validTo?.Date ?? DBNull.Value), ("@R", Blank(remark)), ("@L", loginUser));
            else if (OrgChangeService.Execute(db, @"UPDATE dbo.TB_M_APPOINTMENT SET POSITION_ID = @P, USERNAME = @U, DECREE_NO = @D,
                    VALID_FROM = @FROM, VALID_TO = @TO, REMARK = @R, CHANGED_BY = @L, CHANGED_DT = GETDATE()
                    WHERE APPOINTMENT_ID = @I AND DELETE_FLAG = 0",
                    ("@P", positionId), ("@U", username), ("@D", Blank(decreeNo)), ("@FROM", validFrom.Date),
                    ("@TO", (object)validTo?.Date ?? DBNull.Value), ("@R", Blank(remark)), ("@L", loginUser), ("@I", id)) == 0)
                return "Appointment not found - refresh the page.";
            return null;
        }

        /// <summary>Removes an appointment (soft delete). Approvals already made keep their approver.</summary>
        public static bool Delete(DBContext db, int id, string loginUser) =>
            OrgChangeService.Execute(db, @"UPDATE dbo.TB_M_APPOINTMENT SET DELETE_FLAG = 1, CHANGED_BY = @L, CHANGED_DT = GETDATE()
                WHERE APPOINTMENT_ID = @I AND DELETE_FLAG = 0", ("@I", id), ("@L", loginUser)) > 0;

        /// <summary>
        /// The appointed position a user signed a step for, when a signing box POS&lt;id&gt; names one:
        /// the user held (any period of) an appointment of it. Null when the position is not appointed
        /// or the user never held it. Used to place the signature and print the role name (Ketua P2K3).
        /// </summary>
        public static string HeldPositionName(DBContext db, string username, int positionId) =>
            string.IsNullOrEmpty(username) ? null
            : OrgChangeService.Scalar(db, @"SELECT TOP 1 P.POSITION_NAME FROM dbo.TB_M_APPOINTMENT A
                JOIN dbo.TB_M_POSITION P ON P.POSITION_ID = A.POSITION_ID AND P.APPROVER_SCOPE = 'APPOINTMENT'
                WHERE A.POSITION_ID = @P AND A.USERNAME = @U AND A.DELETE_FLAG = 0", ("@P", positionId), ("@U", username)) as string;
    }
}
