using DMS.Common.Controllers;
using DMS.Common.Models;
using DMS.Models;
using DMS.Models.DB;
using DMS.Models.DB.Commons;
using DMS.Models.Repo;
using Microsoft.AspNetCore.Mvc;
using System.Data;
using System.Text;

namespace DMS.Controllers
{
    public class WorkflowDocController : BaseController
    {
        DBContext db;
        public WorkflowDocController(DBContext db)
        {
            this.db = db;
        }

        private WorkflowDocRepo workflowDocRepo         = WorkflowDocRepo.Instance;
        private PositionMasterRepo positionMasterRepo   = PositionMasterRepo.Instance;

        public ActionResult Index()
        {
            if (HttpContext.Session.GetString("USERNAME") == null)
            {
                return Redirect("/Auth/Login");
            }
            else
            {
                string menuURLList = HttpContext.Session.GetString("menuURL");

                if (!menuURLList.Contains("/WorkflowDoc/Index"))
                {
                    Response.StatusCode = 403;
                    return View("Error403");
                }
            }

            // add authorization function
            ViewData["Add"]    = HttpContext.Session.GetString("functionList").Contains("WORKFLOWDOC-ADD");
            ViewData["Edit"]   = HttpContext.Session.GetString("functionList").Contains("WORKFLOWDOC-EDIT");
            ViewData["Delete"] = HttpContext.Session.GetString("functionList").Contains("WORKFLOWDOC-DELETE");

            ViewData["Title"] = "Approval Workflow Setup";

            return View();
        }

        public ActionResult Search(WorkflowDocArr data, bool initialMode)
        {
            try
            {
                var draw = Request.Form["draw"].FirstOrDefault();
                var start = Request.Form["start"].FirstOrDefault();
                var length = Request.Form["length"].FirstOrDefault();
                int pageSize = length != null ? Convert.ToInt32(length) : 0;
                int skip = start != null ? Convert.ToInt32(start) : 0;
                int pageNumber = skip / pageSize + 1;
                int recordsTotal = 0;
                if (initialMode == true)
                {
                    var jsonData = new { draw = draw, recordsFiltered = recordsTotal, recordsTotal = recordsTotal, data = "" };
                    return Ok(jsonData);
                }
                else
                {
                    var dataList = workflowDocRepo.Search(data, db, pageNumber, pageSize);
                    var dataCount = workflowDocRepo.Search(data, db, null, null).Count;
                    recordsTotal = dataCount;
                    var jsonData = new { draw = draw, recordsFiltered = recordsTotal, recordsTotal = recordsTotal, data = dataList };
                    return Ok(jsonData);
                }
            }
            catch (Exception ex)
            {
                return Json("Error : " + ex.Message);
            }
        }

        public JsonResult GetByCode(WorkflowDoc data)
        {
            try
            {
                IList<WorkflowDoc> result = workflowDocRepo.GetByCode(data, db);
                return Json(new { status = true, data = result });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Saves a workflow (2026-12-14): name, level, categories (none = default of the level) and the
        /// approval steps in order. The creator's step ("Dibuat Oleh") is always put first here - the
        /// browser sends the approval steps only. Editing replaces the workflow (delete + save) in one
        /// transaction; its level and active state stay as saved.
        /// </summary>
        [HttpPost]
        public ActionResult AddEdit([FromBody] List<WorkflowDoc> data)
        {
            if (data == null || data.Count == 0)
            {
                return Json(new { status = false, message = "Workflow data is empty." });
            }
            if (!HasFunction(data[0].WORKFLOW_DOC_ID == null ? "WORKFLOWDOC-ADD" : "WORKFLOWDOC-EDIT"))
            {
                return NotAuthorized();
            }
            var steps = data.Where(w => w.IS_CREATOR != true && w.POSITION_ID != null).ToList();
            if (steps.Count == 0)
            {
                return Json(new { status = false, message = "Add at least one approval step." });
            }

            using var transaction = db.Database.BeginTransaction();
            try
            {
                WorkflowDoc temp = new WorkflowDoc
                {
                    WORKFLOW_DOC_ID = data[0].WORKFLOW_DOC_ID,
                    DOCUMENT_LEVEL = data[0].DOCUMENT_LEVEL,
                    WORKFLOW_NAME = data[0].WORKFLOW_NAME,
                    CATEGORY_IDS = data[0].CATEGORY_IDS,
                };

                if (temp.WORKFLOW_DOC_ID != null)
                {
                    // Edit: level and active state come from the saved workflow, not from the browser.
                    WorkflowDoc existing = workflowDocRepo.GetByCode(new WorkflowDoc { WORKFLOW_DOC_ID = temp.WORKFLOW_DOC_ID }, db).FirstOrDefault();
                    if (existing == null)
                    {
                        transaction.Rollback();
                        return Json(new { status = false, message = "Workflow not found. It may have been deleted - refresh the page." });
                    }
                    temp.DOCUMENT_LEVEL = existing.DOCUMENT_LEVEL;
                    temp.IS_ACTIVE      = existing.IS_ACTIVE;

                    DBResult deleted = workflowDocRepo.Delete(temp, GetLoginUsername(), db);
                    if (!deleted.status)
                    {
                        transaction.Rollback();
                        return Json(deleted);
                    }
                }

                DBResult resultHeader = workflowDocRepo.InsertHeader(temp, GetLoginUsername(), db);
                if (!resultHeader.status)
                {
                    transaction.Rollback();
                    return Json(resultHeader);
                }
                int id = resultHeader.returnId;

                var rows = new List<WorkflowDoc> { new WorkflowDoc { WORKFLOW_DOC_ID = id, WORKFLOW_SEQ = 1, IS_CREATOR = true, LABEL = "Dibuat Oleh" } };
                int seq = 2;
                foreach (var step in steps.OrderBy(w => w.WORKFLOW_SEQ ?? int.MaxValue))
                {
                    rows.Add(new WorkflowDoc { WORKFLOW_DOC_ID = id, WORKFLOW_SEQ = seq++, POSITION_ID = step.POSITION_ID, LABEL = step.LABEL, IS_MANDATORY = step.IS_MANDATORY });
                }

                DBResult result = resultHeader;
                foreach (var row in rows)
                {
                    result = workflowDocRepo.InsertDetail(row, GetLoginUsername(), db);
                    if (!result.status)
                    {
                        transaction.Rollback();
                        return Json(result);
                    }
                }

                // the form shows which categories move from another workflow and asks first
                result = workflowDocRepo.SetCategories(id, temp.CATEGORY_IDS, GetLoginUsername(), db, move: true);
                if (!result.status)
                {
                    transaction.Rollback();
                    return Json(result);
                }

                transaction.Commit();
                return Json(new { status = true, message = "Workflow saved.", id });
            }
            catch (Exception ex)
            {
                transaction.Rollback();
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>
        /// Active positions with their level, for the step list and the Simulation panel of the form
        /// (2026-12-14): the panel applies the same rules as fn_WorkflowDoc_Steps in the browser.
        /// </summary>
        public JsonResult GetPositions()
        {
            if (GetLoginUsername() == null) return Json(new { status = false, message = "Session expired. Please log in again." });
            try
            {
                var list = positionMasterRepo.Search(new PositionMaster(), db, null, null)
                    .Where(p => p.POSITION_ID != null && p.DELETE_FLAG != 1)
                    .OrderBy(p => p.POSITION_LEVEL ?? int.MaxValue).ThenBy(p => p.POSITION_ID)
                    .Select(p => new { id = p.POSITION_ID, name = p.POSITION_NAME, level = p.POSITION_LEVEL })
                    .ToList();
                return Json(new { status = true, data = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // Paging untuk select2 (site.js meminta halaman berikutnya selama hasil >= pageLimit)
        static List<Select2> Page(List<Select2> list, string pageLimit, string page)
        {
            int size = int.TryParse(pageLimit, out int l) && l > 0 ? l : 10;
            int number = int.TryParse(page, out int p) && p > 0 ? p : 1;
            return list.Skip((number - 1) * size).Take(size).ToList();
        }

        /// <summary>
        /// The categories of a level for the checkbox list of the form (2026-12-14), with the active
        /// workflow that already serves each one (USED_BY; the edited workflow itself not counted) -
        /// a category has one active workflow, so those are shown but cannot be ticked here.
        /// </summary>
        public JsonResult GetLevelCategories(int level, int? workflowId)
        {
            if (GetLoginUsername() == null) return Json(new { status = false, message = "Session expired. Please log in again." });
            try
            {
                var rows = Services.OrgChangeService.Query(db, @"
                    SELECT M.DOCUMENT_ID, M.DOCUMENT_CODE, M.DOCUMENT_NAME, ISNULL(M.DELETE_FLAG, 0) AS DELETE_FLAG,
                           (SELECT TOP 1 ISNULL(H.WORKFLOW_NAME, '#' + CAST(H.WORKFLOW_DOC_ID AS VARCHAR))
                            FROM dbo.TB_M_WORKFLOW_DOC_CATEGORY K
                            JOIN dbo.TB_M_WORKFLOW_DOC_H H ON H.WORKFLOW_DOC_ID = K.WORKFLOW_DOC_ID
                            WHERE K.DOCUMENT_ID = M.DOCUMENT_ID AND H.IS_ACTIVE = 1 AND H.CREATOR_LEVEL IS NULL
                            AND (@W IS NULL OR H.WORKFLOW_DOC_ID <> @W)) AS USED_BY
                    FROM dbo.TB_M_DOCUMENT M
                    WHERE M.[LEVEL] = @L AND ISNULL(M.DELETE_FLAG, 0) <> 2
                    ORDER BY M.DOCUMENT_CODE", ("@L", level), ("@W", (object)workflowId ?? DBNull.Value));
                return Json(new { status = true, data = rows });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>Dropdown "Document Category" (opsional) - kategori di Document Level terpilih.</summary>
        public JsonResult GetDocumentCategories(string q, string param, string pageLimit, string page)
        {
            try
            {
                if (!int.TryParse(param, out int level))
                {
                    return Json(new { status = true, items = new List<Select2>() });
                }
                var list = DocumentMasterRepo.Instance.Search(new DocumentMaster { LEVEL = level }, db, null, null)
                    .Where(m => m.LEVEL == level)
                    .OrderBy(m => m.DOCUMENT_CODE)
                    .Select(m => new Select2 { id = m.DOCUMENT_ID.ToString(), text = m.DOCUMENT_CODE + " - " + m.DOCUMENT_NAME })
                    .Where(s => string.IsNullOrWhiteSpace(q) || s.text.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                return Json(new { status = true, items = Page(list, pageLimit, page) });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult Delete(WorkflowDoc data)
        {
            if (!HasFunction("WORKFLOWDOC-DELETE"))
            {
                return NotAuthorized();
            }

            DBResult result = null;
            try
            {
                result = workflowDocRepo.Delete(data, GetLoginUsername(), db);
                return Json(result);
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public JsonResult SetActive(int id, bool isActive)
        {
            if (!HasFunction("WORKFLOWDOC-EDIT"))
            {
                return NotAuthorized();
            }

            try
            {
                return Json(workflowDocRepo.SetActive(id, isActive, GetLoginUsername(), db));
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>Peringatan dampak sebelum alur disimpan (EDIT), diaktifkan (ACTIVATE), dinonaktifkan (DEACTIVATE), atau dihapus (DELETE).</summary>
        [HttpPost]
        public JsonResult GetImpact(int id, string action)
        {
            if (!HasFunction(action == "DELETE" ? "WORKFLOWDOC-DELETE" : "WORKFLOWDOC-EDIT"))
            {
                return NotAuthorized();
            }

            try
            {
                WorkflowImpact impact = workflowDocRepo.Impact(id, db);
                if (impact == null)
                {
                    return Json(new { status = false, message = "Workflow not found. It may have been deleted - refresh the page." });
                }
                List<string> lines = ImpactLines(impact, action, out bool warning);
                return Json(new { status = true, lines, warning });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        // warning = perubahan ini membuat dokumen baru ditolak; dialognya tampil kuning.
        static List<string> ImpactLines(WorkflowImpact w, string action, out bool warning)
        {
            warning = false;
            var lines = new List<string>();
            string cats = string.IsNullOrEmpty(w.CATEGORY_CODES) ? null : w.CATEGORY_CODES;
            string served = w.IS_DEFAULT
                ? "Level " + w.DOCUMENT_LEVEL + " documents without a workflow of their own" + (cats == null ? "" : " (" + cats + ")")
                : (cats ?? "its categories") + " documents";

            if (action == "ACTIVATE")
            {
                lines.Add("New " + served + " will use this workflow.");
            }
            else if (!w.IS_ACTIVE)
            {
                lines.Add(action == "EDIT"
                    ? "This workflow is inactive. The changes take effect after it is activated."
                    : "This workflow is inactive, so new documents are not affected.");
            }
            else if (action == "EDIT")
            {
                lines.Add("The changes apply to new " + served + ".");
            }
            else if (!w.IS_DEFAULT && w.HAS_FALLBACK)
            {
                lines.Add("New " + served + " will use the default Level " + w.DOCUMENT_LEVEL + " workflow.");
            }
            else if (cats != null)
            {
                warning = true;
                lines.Add("New " + served + " will be rejected: no other workflow serves them. Add them to another workflow first.");
            }

            if (w.IN_PROGRESS_DOCS > 0)
            {
                lines.Add(w.IN_PROGRESS_DOCS + " document(s) in approval keep their current approvers.");
            }
            if (w.REJECTED_DOCS > 0)
            {
                lines.Add(w.REJECTED_DOCS + " rejected document(s) will follow the workflow in force when resubmitted.");
            }
            return lines;
        }

        // Dicek di server: menyembunyikan tombol di tampilan saja tidak mencegah
        // permintaan langsung ke action-nya.
        bool HasFunction(string functionId)
        {
            string functionList = HttpContext.Session.GetString("functionList");
            return GetLoginUsername() != null && functionList != null && functionList.Contains(functionId);
        }

        JsonResult NotAuthorized()
        {
            return Json(new { status = false, message = "You are not authorized to perform this action." });
        }

        public JsonResult GetPositionName(string q, string pageLimit, string page)
        {
            try
            {
                AjaxResult ajaxResult = new AjaxResult();
                RepoResult repoResult = new RepoResult();

                PositionMaster oWorkflow = new PositionMaster();
                if (q != null)
                    oWorkflow.POSITION_NAME = '*' + q + '*';

                int result, pageInt;

                if (int.TryParse(page, out result))
                {
                    pageInt = int.Parse(page);
                }
                else
                {
                    pageInt = 1;
                }

                IList<PositionMaster> dataList = positionMasterRepo.Search(oWorkflow, db, pageInt, int.Parse(pageLimit));

                var list = new List<Select2>();
                foreach (var data in dataList)
                {
                    list.Add(new Select2() { text = data.POSITION_NAME, id = data.POSITION_ID?.ToString() });
                    //list.Add(new Select2() { text = data.POSITION_NAME, id = data.POSITION_ID });
                }
                return Json(new { status = true, items = list });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

    }
}
