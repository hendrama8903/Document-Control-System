using DMS.Common.Models;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;
using System.Threading.Tasks;

namespace DMS.Models.DB
{
    [Table("TB_M_DOCUMENT")]
    public class DocumentMaster : BaseModel
    {
        [Key]
        public int? DOCUMENT_ID { get; set; }
        public string? DOCUMENT_CODE { get; set; }
        public string? DOCUMENT_NAME { get; set; }
        public int? LEVEL { get; set; }
        public string? LEVEL_VAL { get; set; }
        public string? FILE_PATH { get; set; }
        public int? REVIEW_CYCLE_MONTHS { get; set; }
        // Management System P3 (2026-11-20): the system the category belongs to, and the file name
        // of its signing template (QMS: the code, others: SYSTEM_CODE). Not read by FromSqlRaw:
        // filled by the controllers (MgmtSystemService), so the SPs mapped to this model stay as they are.
        [NotMapped]
        public string? MGMT_SYSTEM { get; set; }
        [NotMapped]
        public string? TEMPLATE_KEY { get; set; }
    }
}
