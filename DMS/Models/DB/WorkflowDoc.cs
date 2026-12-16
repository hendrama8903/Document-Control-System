using DMS.Common.Models;

namespace DMS.Models.DB
{
    // 2026-12-14 (SQL/WorkflowSimplify_Migration_20261214.sql): no creator level any more - one workflow
    // for every creator, step 1 is the creator (IS_CREATOR); a workflow serves several categories
    // (TB_M_WORKFLOW_DOC_CATEGORY, none = default of its level). FromSqlRaw: every property here must
    // be a column of sp_Workflow_DocGetByCode.
    public partial class WorkflowDoc : BaseModel
    {
        public int? WORKFLOW_DOC_ID { get; set; }
        public int? DOCUMENT_LEVEL { get; set; }
        public string? WORKFLOW_NAME { get; set; }
        // Alur nonaktif tidak dipakai dokumen baru (2026-11-07)
        public bool? IS_ACTIVE { get; set; }
        /// <summary>DOCUMENT_IDs, comma separated; empty = default workflow of the level.</summary>
        public string? CATEGORY_IDS { get; set; }
        /// <summary>"CODE - Name" of each category, separated by '|'.</summary>
        public string? CATEGORY_CODES { get; set; }
        public int? WORKFLOW_SEQ { get; set; }
        public int? POSITION_ID { get; set; }
        public string? POSITION_NAME { get; set; }
        public string? LABEL { get; set; }
        // Approver wajib: kalau tidak ditemukan dokumen tidak bisa dibuat (2026-11-06)
        public bool? IS_MANDATORY { get; set; }
        /// <summary>The creator's step ("Dibuat Oleh"), always the first; no position.</summary>
        public bool? IS_CREATOR { get; set; }
    }
    // Grid row of sp_Workflow_DocSearch (FromSqlRaw: same columns).
    public partial class WorkflowDocArr : BaseModel
    {
        public int? WORKFLOW_DOC_ID { get; set; }
        public int? DOCUMENT_LEVEL { get; set; }
        public string? WORKFLOW_NAME { get; set; }
        public bool? IS_ACTIVE { get; set; }
        public string? CATEGORY_CODES { get; set; }
        public string? CATEGORY_IDS { get; set; }
        /// <summary>Number of approval steps (the creator's not counted).</summary>
        public int? WORKFLOW_SEQ { get; set; }
        /// <summary>The chain: "Creator > Section Head > Dept. Head *".</summary>
        public string? POSITION_NAME { get; set; }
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
        /// <summary>Extra step up to the next position above the creator (2026-12-14).</summary>
        public bool IS_ESCALATED { get; set; }
    }

    /// <summary>Bahan peringatan dampak perubahan alur (sp_Workflow_DocImpact).</summary>
    public class WorkflowImpact
    {
        public bool IS_ACTIVE { get; set; }
        public int DOCUMENT_LEVEL { get; set; }
        /// <summary>No categories: the default of its level.</summary>
        public bool IS_DEFAULT { get; set; }
        /// <summary>The categories served (a default: those of its level without a workflow of their own).</summary>
        public string? CATEGORY_CODES { get; set; }
        /// <summary>A category workflow: the level still has an active default to fall back to.</summary>
        public bool HAS_FALLBACK { get; set; }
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
