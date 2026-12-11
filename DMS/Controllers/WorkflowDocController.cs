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
            // the management systems a workflow is set up for (2026-11-20)
            ViewData["MgmtSystems"] = System.Text.Json.JsonSerializer.Serialize(
                Services.MgmtSystemService.AllSystems(db).Select(s => new { code = s.Code, name = s.Name }));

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
                WorkflowDoc first = result.FirstOrDefault();
                // CREATOR_LEVEL = POSITION_LEVEL pembuat (bukan POSITION_ID) - teksnya
                // dibentuk dari semua jabatan di level itu, sama seperti dropdown.
                string creatorText = first?.CREATOR_LEVEL == null ? null : CreatorLevelText(first.CREATOR_LEVEL.Value);
                string categoryText = null;
                if (first?.DOCUMENT_ID != null)
                {
                    DocumentMaster category = DocumentMasterRepo.Instance.Search(new DocumentMaster { DOCUMENT_ID = first.DOCUMENT_ID }, db, null, null)
                        .FirstOrDefault(m => m.DOCUMENT_ID == first.DOCUMENT_ID);
                    categoryText = category == null ? "#" + first.DOCUMENT_ID : category.DOCUMENT_CODE + " - " + category.DOCUMENT_NAME;
                }
                string mgmtSystem = Services.MgmtSystemService.CategorySystem(db, first?.DOCUMENT_ID);
                return Json(new { status = true, data = result, creatorText, categoryText, mgmtSystem });
            }
            catch (Exception ex)
            {
                return Json(new { status = false, message = ex.Message });
            }
        }

        [HttpPost]
        public ActionResult AddEdit([FromBody] List<WorkflowDoc> data)
        {
            if (data == null || data.Count == 0)
            {
                return Json(new { status = false, message = "Detail Workflow cannot be empty" });
            }
            if (!HasFunction(data[0].WORKFLOW_DOC_ID == null ? "WORKFLOWDOC-ADD" : "WORKFLOWDOC-EDIT"))
            {
                return NotAuthorized();
            }

            // System first (2026-11-20): a level default serves QMS only, so another system's workflow
            // belongs to one of its categories, and the category has to be of that system
            if (data[0].WORKFLOW_DOC_ID == null)
            {
                string system = string.IsNullOrWhiteSpace(data[0].MGMT_SYSTEM) ? "QMS" : data[0].MGMT_SYSTEM.Trim();
                if (data[0].DOCUMENT_ID == null && system != "QMS")
                    return Json(new { status = false, message = system + " has no default workflow: choose the Document Category this workflow is for." });
                if (data[0].DOCUMENT_ID != null && Services.MgmtSystemService.CategorySystem(db, data[0].DOCUMENT_ID) != system)
                    return Json(new { status = false, message = "The Document Category does not belong to " + system + "." });
            }

            // Hapus alur lama + simpan ulang dalam SATU transaksi: dulu kalau simpan
            // header/detail gagal (mis. kombinasi dobel), alur lama sudah terlanjur
            // terhapus.
            using var transaction = db.Database.BeginTransaction();
            try
            {
                WorkflowDoc temp = new WorkflowDoc();
                temp.WORKFLOW_DOC_ID = data[0].WORKFLOW_DOC_ID;
                temp.DOCUMENT_LEVEL  = data[0].DOCUMENT_LEVEL;
                temp.CREATOR_LEVEL   = data[0].CREATOR_LEVEL;
                temp.DOCUMENT_ID     = data[0].DOCUMENT_ID;

                if (temp.WORKFLOW_DOC_ID != null)
                {
                    // Edit: kunci alur dan statusnya diambil dari data tersimpan, bukan
                    // dari kiriman browser, supaya alur nonaktif tetap nonaktif.
                    WorkflowDoc existing = workflowDocRepo.GetByCode(new WorkflowDoc { WORKFLOW_DOC_ID = temp.WORKFLOW_DOC_ID }, db).FirstOrDefault();
                    if (existing == null)
                    {
                        transaction.Rollback();
                        return Json(new { status = false, message = "Workflow not found. It may have been deleted - refresh the page." });
                    }
                    temp.DOCUMENT_LEVEL = existing.DOCUMENT_LEVEL;
                    temp.CREATOR_LEVEL  = existing.CREATOR_LEVEL;
                    temp.DOCUMENT_ID    = existing.DOCUMENT_ID;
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

                DBResult result = resultHeader;
                foreach (var workflow in data.OrderBy(w => w.WORKFLOW_SEQ))
                {
                    workflow.WORKFLOW_DOC_ID = resultHeader.returnId;
                    result = workflowDocRepo.InsertDetail(workflow, GetLoginUsername(), db);
                    if (!result.status)
                    {
                        transaction.Rollback();
                        return Json(result);
                    }
                }

                transaction.Commit();
                return Json(result);
            }
            catch (Exception ex)
            {
                transaction.Rollback();
                return Json(new { status = false, message = ex.Message });
            }
        }

        /// <summary>Dropdown "Creator Level": satu pilihan per POSITION_LEVEL, berisi semua jabatan di level itu.</summary>
        public JsonResult GetCreatorLevels(string q, string pageLimit, string page)
        {
            try
            {
                var list = positionMasterRepo.Search(new PositionMaster(), db, null, null)
                    .Where(p => p.POSITION_LEVEL != null)
                    .GroupBy(p => p.POSITION_LEVEL.Value)
                    .OrderBy(g => g.Key)
                    .Select(g => new Select2 { id = g.Key.ToString(), text = "Level " + g.Key + " - " + string.Join(", ", g.Select(p => p.POSITION_NAME)) })
                    .Where(s => string.IsNullOrWhiteSpace(q) || s.text.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                return Json(new { status = true, items = Page(list, pageLimit, page) });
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
        /// The approval steps a guideline sets for a system and level (2026-11-20), to start a workflow
        /// from: K3L SHE/ACU-SFH-01/005, ENV SHE/ACU-ENV-02/006 ("Min. X" taken as X). The first step
        /// ("Dibuat") is the creator: a position of the workflow's creator level. Positions are looked
        /// up by name in Position Master; a missing one is reported, not guessed.
        /// </summary>
        [HttpGet]
        public JsonResult GetGuidelineSteps(string mgmtSystem, int level, int? creatorLevel)
        {
            if (HttpContext.Session.GetString("USERNAME") == null) return Json(new { status = false, message = "Session expired." });
            var guide = new Dictionary<string, (string Creator, string[][] Steps)>
            {
                // { label, position, alternative }
                ["K3L1"] = ("Division Head SHE", new[] { new[] { "Diperiksa Oleh", "Executive Officer", null }, new[] { "Disetujui Oleh", "Ketua P2K3", null } }),
                ["K3L2"] = ("Sekretariat SMK3", new[] { new[] { "Diperiksa Oleh", "Dept. Head", "Sekretaris P2K3" }, new[] { "Disetujui Oleh", "Executive Officer", null } }),
                ["K3L3"] = ("Staff SHE", new[] { new[] { "Diperiksa Oleh", "Section Head", null }, new[] { "Disetujui Oleh", "Dept. Head", "Sekretaris P2K3" } }),
                ["K3L4"] = ("Staff SHE", new[] { new[] { "Diperiksa Oleh", "Section Head", null }, new[] { "Disetujui Oleh", "Dept. Head", "Sekretaris P2K3" } }),
                ["ENV1"] = ("Division Head SHE", new[] { new[] { "Diperiksa Oleh", "Executive Officer", null }, new[] { "Disetujui Oleh", "Presiden Direktur", null } }),
                ["ENV2"] = ("Section Head SHE", new[] { new[] { "Diperiksa Oleh", "Div. Head", null }, new[] { "Disetujui Oleh", "Executive Officer", null } }),
                ["ENV3"] = ("Staff", new[] { new[] { "Diperiksa Oleh", "Section Head", null }, new[] { "Disetujui Oleh", "Dept. Head", null } }),
                ["ENV4"] = ("Staff", new[] { new[] { "Diperiksa Oleh", "Section Head", null }, new[] { "Disetujui Oleh", "Dept. Head", null } }),
            };
            string key = (mgmtSystem ?? "").Trim().ToUpperInvariant() + level;
            if (!guide.TryGetValue(key, out var g))
                return Json(new { status = false, message = "No approval guideline is set up for " + mgmtSystem + " level " + level + "." });
            if (creatorLevel == null)
                return Json(new { status = false, message = "Choose the Creator Level first: the first step is the creator." });

            var positions = positionMasterRepo.Search(new PositionMaster(), db, null, null);
            PositionMaster ByName(string name) => name == null ? null
                : positions.FirstOrDefault(p => string.Equals((p.POSITION_NAME ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
            PositionMaster creatorPosition = positions.Where(p => p.POSITION_LEVEL == creatorLevel).OrderBy(p => p.POSITION_ID).FirstOrDefault();
            if (creatorPosition == null) return Json(new { status = false, message = "No position has creator level " + creatorLevel + "." });

            var missing = g.Steps.SelectMany(s => new[] { s[1], s[2] }).Where(n => n != null && ByName(n) == null).Distinct().ToList();
            if (missing.Count > 0)
                return Json(new { status = false, message = "Position Master has no " + string.Join(", ", missing) + "." });

            var steps = new List<object> { new { WORKFLOW_SEQ = 1, POSITION_ID = creatorPosition.POSITION_ID, POSITION_NAME = creatorPosition.POSITION_NAME,
                IS_MANDATORY = true, LABEL = "Dibuat Oleh", ALT_POSITION_ID = (int?)null, ALT_POSITION_NAME = (string)null } };
            int seq = 2;
            foreach (var s in g.Steps)
            {
                var p = ByName(s[1]); var alt = ByName(s[2]);
                steps.Add(new { WORKFLOW_SEQ = seq++, POSITION_ID = p.POSITION_ID, POSITION_NAME = p.POSITION_NAME, IS_MANDATORY = true,
                    LABEL = s[0], ALT_POSITION_ID = alt?.POSITION_ID, ALT_POSITION_NAME = alt?.POSITION_NAME });
            }
            return Json(new { status = true, creator = g.Creator, steps });
        }

        string CreatorLevelText(int level)
        {
            var names = positionMasterRepo.Search(new PositionMaster(), db, null, null)
                .Where(p => p.POSITION_LEVEL == level)
                .Select(p => p.POSITION_NAME);
            return "Level " + level + " - " + string.Join(", ", names);
        }

        /// <summary>Dropdown "Document Category" (opsional) - kategori di Document Level terpilih.</summary>
        public JsonResult GetDocumentCategories(string q, string param, string pageLimit, string page, string mgmtSystem = null)
        {
            try
            {
                if (!int.TryParse(param, out int level))
                {
                    return Json(new { status = true, items = new List<Select2>() });
                }
                // a code may repeat across management systems (P3, 2026-11-20): non-QMS ones show their system
                var categorySystems = Services.MgmtSystemService.CategorySystems(db);
                string SystemOf(DocumentMaster m) => m.DOCUMENT_ID != null && categorySystems.TryGetValue(m.DOCUMENT_ID.Value, out var s) ? s : "QMS";
                var list = DocumentMasterRepo.Instance.Search(new DocumentMaster { LEVEL = level, MGMT_SYSTEM = string.IsNullOrWhiteSpace(mgmtSystem) ? null : mgmtSystem.Trim() }, db, null, null)
                    .Where(m => m.LEVEL == level)
                    .OrderBy(m => SystemOf(m) == "QMS" ? "" : SystemOf(m)).ThenBy(m => m.DOCUMENT_CODE)
                    .Select(m => new Select2 { id = m.DOCUMENT_ID.ToString(), text = string.IsNullOrWhiteSpace(mgmtSystem)
                        ? Services.MgmtSystemService.CategoryLabel(SystemOf(m), m.DOCUMENT_CODE + " - " + m.DOCUMENT_NAME)
                        : m.DOCUMENT_CODE + " - " + m.DOCUMENT_NAME })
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
            string creator = "creator level " + w.CREATOR_LEVEL + " (" + w.CREATOR_USERS + " active user(s))";

            if (action == "ACTIVATE")
            {
                lines.Add(w.IS_CATEGORY_WORKFLOW
                    ? "New " + w.DOCUMENT_CODE + " documents by " + creator + " will use this workflow."
                    : "New Level " + w.DOCUMENT_LEVEL + " documents by " + creator + " in categories without their own workflow will use this workflow.");
            }
            else if (!w.IS_ACTIVE)
            {
                lines.Add(action == "EDIT"
                    ? "This workflow is inactive. The changes take effect after it is activated."
                    : "This workflow is inactive, so new documents are not affected.");
            }
            else if (action == "EDIT")
            {
                lines.Add("The changes apply to new documents by " + creator + ".");
            }
            else if (!w.IS_CATEGORY_WORKFLOW)
            {
                warning = true;
                lines.Add(char.ToUpper(creator[0]) + creator.Substring(1) + " will have no default workflow for Level " + w.DOCUMENT_LEVEL
                    + ". New documents that rely on it will be rejected."
                    + (string.IsNullOrEmpty(w.DEPENDENT_CATEGORIES) ? "" : " Categories affected: " + w.DEPENDENT_CATEGORIES + "."));
            }
            else if (w.HAS_DEFAULT_WORKFLOW)
            {
                lines.Add("New " + w.DOCUMENT_CODE + " documents by " + creator + " will use the default Level " + w.DOCUMENT_LEVEL + " workflow.");
            }
            else
            {
                warning = true;
                lines.Add("New " + w.DOCUMENT_CODE + " documents by " + creator + " will be rejected, because Level " + w.DOCUMENT_LEVEL + " has no default workflow for them.");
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
