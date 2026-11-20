using DMS.Common.Models;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
//Recommit DINA
//Recommit DINA 2

namespace DMS.Models.DB
{
    [Table("TB_R_DOCUMENT")]
    public class DocumentMaintenance : BaseModel
    {
        [Key]
        public int? DOCUMENT_TRANSACTION_ID { get; set; }
        public int? DOCUMENT_ID { get; set; }
        public string? DOCUMENT_NAME { get; set; }
        public string? DOCUMENT_TYPE { get; set; }
        public string? PROCESS_CODE { get; set; }
        public string? COMPANY_CODE { get; set; }
        public string? SECTION_CODE { get; set; }
        public string? SECTION_NAME { get; set; }
        public string? ITEM_CHANGED { get; set; }
        public string? REASON { get; set; }
        public string? EXTERNAL_FLAG { get; set; }
        public string? REFERENCE_NO { get; set; }
        public string? SOURCE { get; set; }
        public DateTime? DOCUMENT_DATE { get; set; }
        public string? FILE_PATH { get; set; }
        public string? STATUS { get; set; }
        public string? STATUS_DISPLAY { get; set; }
        public int? REVISION { get; set; }
        public int? APPROVAL_ID { get; set; }
        public int? DELETE_FLAG { get; set; }
        public int? DEPARTMENT_ID { get; set; }
        public string? DEPARTMENT_CODE { get; set; }
        public string? DISTRIBUTION { get; set; }
        public string? DEPARTMENT_NAME { get; set; }
        public int? CLASSIFIED { get; set; }
        public string? CLASSIFIED_VAL { get; set; }
        public string? DOCUMENT_YEAR { get; set; }
        public string? DOCUMENT_CODE { get; set; }
        public string? DIVISION { get; set; }
        public string? DIVISION_NAME { get; set; }
        public string? IS_APPROVED { get; set; }
        public string? IMPACT_OTHER_FLAG { get; set; }
        public int? LEVEL_CODE { get; set; }
        public string? DOCUMENT_TRANSACTION_NAME { get; set; }
        public string? DOCUMENT_CREATOR { get; set; }
        public DateTime? DOCUMENT_REVISION_0_DATE { get; set; }
        public DateTime? NEXT_REVIEW_DATE { get; set; }
        public string? P4D_STATUS_VAL { get; set; }
        public string? CATEGORY_CODE { get; set; }

        // Progress approval berjenjang saat ini (TB_R_APPROVAL_H/D) - biar approver
        // (mis. DeptHead) tidak perlu buka satu-satu untuk tahu dokumen mana yang
        // levelnya sudah lewat dia vs yang benar-benar butuh aksinya di grid list
        // (request Hendra 2026-08-14). Cuma relevan saat STATUS = Waiting Approval.
        public int? CURRENT_APPROVAL_SEQ { get; set; }
        public int? TOTAL_APPROVAL_SEQ { get; set; }
        public string? CURRENT_APPROVAL_LABEL { get; set; }
        public string? CURRENT_APPROVER { get; set; }
        public string? CURRENT_APPROVER_NAME { get; set; }

        [NotMapped]
        public string? NOT_EXIST_FLAG { get; set; }
        [NotMapped]
        public string? REVISION_ALLOWAL_FLAG { get; set; }
        [NotMapped]
        public string? EXCLUDE_MIGRATION_FLAG { get; set; }
        [NotMapped]
        public int? MANUAL_SEQ_NO { get; set; }
        // Fitur "Divisi Terkait" (SPR/SIPOCOR Level 2) - kode divisi terpilih
        // dipisah koma (mis. "CED,FAD,ITD"), dikirim dari form Add Document,
        // bukan kolom TB_R_DOCUMENT (lihat TB_R_DOCUMENT_RELATED_DIVISION).
        [NotMapped]
        public string? RELATED_DIVISIONS { get; set; }
        // Revision with a new number (Organization Change tahap 3, 2026-11-19): the number is
        // built from the current owner department, the old one becomes the reference.
        [NotMapped]
        public bool? RENUMBER { get; set; }
        // Management System of a new document (QMS / K3L / ..., 2026-11-19); a revision keeps its own
        [NotMapped]
        public string? MGMT_SYSTEM { get; set; }
        // Parent document of a Level 4 form whose system numbers it from a parent (K3L,
        // HMMI/FR/K3L/PRO-001/001; Management System P2, 2026-11-20). Optional; a revision keeps its own.
        [NotMapped]
        public string? PARENT_DOCUMENT_CODE { get; set; }
    }
}
