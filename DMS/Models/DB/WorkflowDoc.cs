using DMS.Common.Models;

namespace DMS.Models.DB
{
    public partial class WorkflowDoc : BaseModel
    {
        public int? WORKFLOW_DOC_ID { get; set; }
        public int? DOCUMENT_LEVEL { get; set; }
        public int? CREATOR_LEVEL { get; set; }
        // Kosong = alur default per level; terisi = alur khusus Document Category (2026-11-06)
        public int? DOCUMENT_ID { get; set; }
        public int? WORKFLOW_SEQ { get; set; }
        public int? POSITION_ID { get; set; }
        public string? POSITION_NAME { get; set; }
        public string? LABEL { get; set; }
        // Approver wajib: kalau tidak ditemukan dokumen tidak bisa dibuat (2026-11-06)
        public bool? IS_MANDATORY { get; set; }
        // Alur nonaktif tidak dipakai dokumen baru (2026-11-07). FromSqlRaw: wajib ada di sp_Workflow_DocGetByCode/GetByName.
        public bool? IS_ACTIVE { get; set; }
        // Either-of-two step (Management System P4, 2026-11-20). FromSqlRaw: in sp_Workflow_DocGetByCode/GetByName.
        public int? ALT_POSITION_ID { get; set; }
        public string? ALT_POSITION_NAME { get; set; }
        // The system the workflow is set up for (form only; the workflow itself is tied to its category).
        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public string? MGMT_SYSTEM { get; set; }
    }
    public partial class WorkflowDocArr : BaseModel
    {
        public int? WORKFLOW_DOC_ID { get; set; }
        public int? DOCUMENT_LEVEL { get; set; }
        public int? CREATOR_LEVEL { get; set; }
        public int? DOCUMENT_ID { get; set; }
        public string? DOCUMENT_CODE { get; set; }
        public bool? IS_ACTIVE { get; set; }
        public int? WORKFLOW_SEQ { get; set; }
        public string? POSITION_ID_ARR { get; set; }
        public string? POSITION_NAME { get; set; }
        public string? CREATOR_NAME { get; set; }
        public string? NOTES { get; set; }
        // its category's system, QMS for a level default (sp_Workflow_DocSearch, 2026-11-20)
        public string? MGMT_SYSTEM { get; set; }
    }

    /// <summary>Satu langkah pratinjau approval chain (sp_WorkflowDoc_Preview).</summary>
    public class WorkflowPreviewStep
    {
        public string STATUS { get; set; }              // OK / AUTO / SKIP / SAME / MISSING / NO_CREATOR / NO_WORKFLOW
        public string? CREATOR_POSITION { get; set; }
        public bool IS_CATEGORY_WORKFLOW { get; set; }
        public int? WORKFLOW_SEQ { get; set; }
        public int? ACTUAL_SEQ { get; set; }
        public int? POSITION_ID { get; set; }
        public string? POSITION_NAME { get; set; }
        public string? LABEL { get; set; }
        public bool IS_MANDATORY { get; set; }
        public string? APPROVER { get; set; }
        public string? APPROVER_NAME { get; set; }
    }

    /// <summary>Bahan peringatan dampak perubahan alur (sp_Workflow_DocImpact).</summary>
    public class WorkflowImpact
    {
        public bool IS_ACTIVE { get; set; }
        public int DOCUMENT_LEVEL { get; set; }
        public int CREATOR_LEVEL { get; set; }
        public bool IS_CATEGORY_WORKFLOW { get; set; }
        public string? DOCUMENT_CODE { get; set; }
        public bool HAS_DEFAULT_WORKFLOW { get; set; }
        public string? DEPENDENT_CATEGORIES { get; set; }
        public int CREATOR_USERS { get; set; }
        public int IN_PROGRESS_DOCS { get; set; }
        public int REJECTED_DOCS { get; set; }
    }

    /// <summary>Jabatan yang bisa muncul di approval chain sebuah kategori (sp_WorkflowDoc_CategoryPositions).</summary>
    public class WorkflowCategoryPositions
    {
        public Dictionary<int, string> Positions { get; } = new Dictionary<int, string>();
        /// <summary>Bagian dari Positions yang jadi approver di alur dan butuh kotak tanda tangan (tanpa jabatan setingkat pembuat).</summary>
        public Dictionary<int, string> ApproverPositions { get; } = new Dictionary<int, string>();
        public int MaxSteps { get; set; }
        public bool HasWorkflow => Positions.Count > 0;
    }
}
