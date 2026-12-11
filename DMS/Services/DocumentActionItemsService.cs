using DMS.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace DMS.Services
{
    /// <summary>
    /// "Needs Action" counts of the Document Control page (2026-11-15) that come from
    /// Document Registration and Print Request.
    /// </summary>
    public static class DocumentActionItemsService
    {
        public class ActionItems
        {
            public int REGISTRATION_WAITING { get; set; }
            public int DISTRIBUTION_NOT_SENT { get; set; }
            public int PRINT_REQUEST_WAITING { get; set; }
        }

        public static ActionItems Get(DBContext db, string mgmtSystem = null)
        {
            using var connection = new SqlConnection(db.Database.GetConnectionString());
            connection.Open();
            using SqlCommand command = connection.CreateCommand();
            command.CommandText = "[dbo].[sp_DocumentControlDashboard_ActionItems]";
            command.CommandType = CommandType.StoredProcedure;
            // Management System filter of the dashboard (2026-11-19)
            command.Parameters.Add(new SqlParameter("@MGMT_SYSTEM", string.IsNullOrWhiteSpace(mgmtSystem) ? DBNull.Value : mgmtSystem.Trim()));
            using SqlDataReader r = command.ExecuteReader();
            if (!r.Read()) return new ActionItems();
            return new ActionItems
            {
                REGISTRATION_WAITING = (int)r["REGISTRATION_WAITING"],
                DISTRIBUTION_NOT_SENT = (int)r["DISTRIBUTION_NOT_SENT"],
                PRINT_REQUEST_WAITING = (int)r["PRINT_REQUEST_WAITING"],
            };
        }
    }
}
