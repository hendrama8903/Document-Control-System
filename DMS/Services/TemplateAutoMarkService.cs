using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DevExpress.Spreadsheet;
using DMS.Models;

namespace DMS.Services
{
    /// <summary>
    /// DCS_ markers put on an old Excel file automatically when it is uploaded (Hendra 2026-12-10).
    /// Most users still upload the form they always used, which has the same layout as the
    /// category template but none of its DCS_ names, so the upload was refused. The markers are
    /// copied from the category template (wwwroot/document/Template), each one found in the
    /// uploaded file by the label written beside it ("No. Dokumen", "Tgl. Revisi") or the heading
    /// above its signature box ("Dibuat Oleh"). A file whose labels moved a row or two gets the
    /// markers moved with them. All or nothing: if one marker cannot be found the file is left as
    /// it is and the upload is refused, naming what was not found (decision 2026-12-10).
    /// Only names are added - the cells, formats and pictures of the file are not touched.
    /// </summary>
    public static class TemplateAutoMarkService
    {
        public class Placed
        {
            public string Key { get; set; }          // F_DOCUMENT_CODE, SIGN_DIBUAT, ...
            public string Sheet { get; set; }
            public int SheetIndex { get; set; }
            public string Reference { get; set; }    // $AE$3 or $AE$29:$AL$33
            public string Label { get; set; }        // how the file itself calls it, e.g. "Tgl. Revisi"
            public bool Moved { get; set; }          // not at the template's address
            public string Card { get; set; }         // the same for the card in the form, in English
        }

        public class Gap
        {
            public string Label { get; set; }        // in the Save error (Indonesian)
            public string Card { get; set; }         // in the card in the form (English)
            public string Sheet { get; set; }
            /// <summary>What the file has where the label should be (2026-12-15), e.g. "Kepala Dept".</summary>
            public string FileText { get; set; }
        }

        public class Result
        {
            /// <summary>False: no template to copy from (nothing was tried).</summary>
            public bool Attempted { get; set; }
            public string TemplateName { get; set; }
            public List<Placed> Placed { get; } = new List<Placed>();
            public List<Gap> Missing { get; } = new List<Gap>();
            public bool Ok => Attempted && Missing.Count == 0 && Placed.Count > 0;

            /// <summary>
            /// Approval sheet mode SHEET (2026-12-15): the template's approval sheet is printed in place of
            /// the file's own, so its markers were not looked for in the file (see InsertApprovalSheet).
            /// </summary>
            public bool SystemApprovalSheet { get; set; }
            public string ApprovalSheet { get; set; }

            /// <summary>Each missing label once, with the sheets it is missing on (Indonesian, for the Save error).</summary>
            public List<(string Label, List<string> Sheets)> MissingByLabel() => Missing
                .GroupBy(g => g.Label)
                .Select(g => (g.Key + FileSays(g, "di file tertulis"), g.Where(x => !string.IsNullOrEmpty(x.Sheet)).Select(x => x.Sheet).Distinct().ToList()))
                .ToList();

            /// <summary>The same in English, for the card in the form.</summary>
            public List<(string Label, List<string> Sheets)> MissingForCard() => Missing
                .GroupBy(g => g.Card ?? g.Label)
                .Select(g => (g.Key + FileSays(g, "the file has"), g.Where(x => !string.IsNullOrEmpty(x.Sheet)).Select(x => x.Sheet).Distinct().ToList()))
                .ToList();

            static string FileSays(IEnumerable<Gap> gaps, string words)
            {
                string text = gaps.Select(x => x.FileText).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                return text == null ? "" : " - " + words + " \"" + text + "\"";
            }

            /// <summary>What was found, one line per field or signature box, for the card in the form.</summary>
            public List<(string Field, string Label, List<string> Sheets)> PlacedByField() => Placed
                .GroupBy(p => (Field: p.Key.StartsWith("F_") ? FieldName(p.Key) : "Signature box", Label: p.Card))
                .Select(g => (g.Key.Field, g.Key.Label, g.Select(x => x.Sheet).Distinct().ToList()))
                .ToList();

            /// <summary>The reason given when a Save is refused.</summary>
            public string FailureMessage()
            {
                if (!Attempted)
                    return TemplateMarkerService.MissingMarkersMessage;
                var groups = MissingByLabel();
                // a few sheets per label: a file with 20 sheets of the same layout made a message of a page
                var parts = groups.Take(8).Select(g => g.Label + (g.Sheets.Count == 0 ? ""
                    : " (sheet " + string.Join(", ", g.Sheets.Take(3)) + (g.Sheets.Count > 3 ? " dan " + (g.Sheets.Count - 3) + " sheet lainnya" : "") + ")")).ToList();
                if (groups.Count > 8) parts.Add("dan " + (groups.Count - 8) + " lainnya");
                bool fileSays = Missing.Any(g => !string.IsNullOrWhiteSpace(g.FileText));
                return "File Excel ini belum memiliki penanda pengesahan (DCS_). DCS sudah mencoba memasangnya otomatis dari template "
                    + TemplateName + ", tetapi bagian berikut tidak ditemukan di file: " + string.Join(", ", parts) + ". "
                    + (fileSays ? "Ubah tulisan di file agar sama dengan template " + TemplateName + ", lalu upload ulang - atau " : "Pastikan label dan kotak tanda tangan di file sama dengan template, atau ")
                    + "unduh template terbaru dari Template Center, salin isi dokumen ke template tersebut, lalu upload ulang.";
            }
        }

        const int MaxRows = 600;
        const int MaxCols = 250;
        const int MaxLabelLength = 60;
        const int MaxShift = 30;

        // ===================================================================
        // Template of a category
        // ===================================================================

        /// <summary>The category's signing template (the file Template Center hands out), or null.</summary>
        public static string CategoryTemplatePath(DBContext db, string webRootPath, int? documentId)
        {
            if (documentId == null) return null;
            var row = OrgChangeService.Query(db,
                "SELECT DOCUMENT_CODE FROM TB_M_DOCUMENT WHERE DOCUMENT_ID = @id",
                ("@id", documentId.Value)).FirstOrDefault();
            if (row?["DOCUMENT_CODE"] is not string key) return null;
            string folder = Path.Combine(webRootPath, "document", "Template");
            foreach (string ext in new[] { ".xlsx", ".xls" })
            {
                string path = Path.Combine(folder, key + ext);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        /// <summary>
        /// Finds the template's markers in <paramref name="upload"/> and, when every one of them is
        /// found, adds them to it as sheet-scoped names. The workbook is left untouched otherwise.
        /// </summary>
        public static Result Apply(Workbook upload, string templatePath, bool systemApprovalSheet = false)
        {
            var result = new Result();
            if (templatePath == null || !File.Exists(templatePath)) return result;

            using var template = new Workbook();
            template.LoadDocument(templatePath);
            if (!TemplateMarkerService.HasMarkers(template)) return result;

            result.Attempted = true;
            result.TemplateName = Path.GetFileNameWithoutExtension(templatePath);
            // mode SHEET: the template's approval sheet is printed instead of the file's, so its
            // signature boxes are not looked for in the file
            string skip = systemApprovalSheet ? ApprovalSheetName(template) : null;
            result.SystemApprovalSheet = skip != null;
            result.ApprovalSheet = skip;
            Plan(upload, template, result, skip);

            if (!result.Ok)
            {
                result.Placed.Clear();
                return result;
            }

            foreach (Placed p in result.Placed)
            {
                Worksheet sheet = upload.Worksheets[p.SheetIndex];
                sheet.DefinedNames.Add(TemplateMarkerService.Prefix + p.Key, "=" + Quote(sheet.Name) + "!" + p.Reference);
            }
            return result;
        }

        /// <summary>
        /// An uploaded file run through <see cref="Apply"/>: the result, and the file with the
        /// markers added when every one was found (null otherwise).
        /// </summary>
        public static (Result Result, byte[] Marked) MarkFile(byte[] original, string extension, string templatePath, bool systemApprovalSheet = false)
        {
            using var workbook = new Workbook();
            using (var ms = new MemoryStream(original))
            {
                workbook.LoadDocument(ms, string.Equals(extension, ".xlsx", StringComparison.OrdinalIgnoreCase) ? DocumentFormat.Xlsx : DocumentFormat.Xls);
            }
            Result result = Apply(workbook, templatePath, systemApprovalSheet);
            return (result, result.Ok ? Save(original, extension, workbook, result) : null);
        }

        // ===================================================================
        // Finding the markers
        // ===================================================================

        class Anchor
        {
            public string Text;
            public string Canon;
            public int Row;
            public int Col;
        }

        class TemplateSheet
        {
            public Worksheet Sheet;
            public Dictionary<string, CellRange> Markers;
            public Dictionary<string, Anchor> AnchorOf = new Dictionary<string, Anchor>(StringComparer.OrdinalIgnoreCase);
            public List<Anchor> Anchors => AnchorOf.Values.Where(a => a != null).Distinct().ToList();
        }

        static void Plan(Workbook upload, Workbook template, Result result, string skipApprovalSheet = null)
        {
            var templateSheets = new List<TemplateSheet>();
            foreach (Worksheet sheet in template.Worksheets)
            {
                if (skipApprovalSheet != null && string.Equals(sheet.Name, skipApprovalSheet, StringComparison.OrdinalIgnoreCase)) continue;
                var markers = TemplateMarkerService.Collect(template, sheet);
                if (markers.Count == 0) continue;
                var ts = new TemplateSheet { Sheet = sheet, Markers = markers };
                foreach (var m in markers)
                {
                    ts.AnchorOf[m.Key] = AnchorFor(sheet, markers, m.Key);
                }
                templateSheets.Add(ts);
            }

            // sheets the template has without markers (DAFTAR REVISI, Manag. Review): a sheet of
            // that name in the file gets none either, even when its header looks like the cover
            var unmarkedNames = new HashSet<string>(template.Worksheets
                .Where(ws => templateSheets.All(t => t.Sheet != ws))
                .Select(ws => SheetCanon(ws.Name)));

            var placedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var looseGaps = new List<Gap>();
            bool anySheet = false;

            for (int i = 0; i < upload.Worksheets.Count; i++)
            {
                Worksheet sheet = upload.Worksheets[i];
                // the file's own approval sheet is replaced when printed (mode SHEET)
                if (skipApprovalSheet != null && IsApprovalSheetOf(sheet, skipApprovalSheet)) continue;
                var index = TextIndex(sheet);
                TemplateSheet match = MatchSheet(sheet, index, templateSheets, unmarkedNames, out bool byName);
                if (match == null) continue;
                anySheet = true;

                var placed = new List<Placed>();
                var gaps = new List<Gap>();
                PlaceOnSheet(sheet, i, index, match, placed, gaps);

                if (byName || gaps.Count == 0)
                {
                    // a sheet named like the template's must have all of its markers
                    result.Placed.AddRange(placed);
                    result.Missing.AddRange(gaps.Where(g => !result.Missing.Any(x => x.Label == g.Label && x.Sheet == g.Sheet)));
                    foreach (Placed p in placed) placedKeys.Add(p.Key);
                }
                else
                {
                    // a sheet that only looks like one (an attachment with the same header) is left
                    // without markers; its gaps are reported only if nothing else covers them
                    looseGaps.AddRange(gaps);
                }
            }

            if (!anySheet)
            {
                result.Missing.Add(new Gap { Label = "lembar dengan tata letak seperti template " + result.TemplateName, Card = "a sheet laid out like the " + result.TemplateName + " template" });
                return;
            }

            // every marker of the template must end up somewhere: a box on the approval sheet
            // that is missing from the file would print no signature at all
            foreach (TemplateSheet ts in templateSheets)
            {
                foreach (var m in ts.Markers)
                {
                    if (placedKeys.Contains(m.Key)) continue;
                    string label = DisplayOf(ts, m.Key);
                    Gap gap = looseGaps.FirstOrDefault(g => g.Label == label) ?? NewGap(ts, m.Key, ts.Sheet.Name);
                    if (!result.Missing.Any(g => g.Label == label))
                        result.Missing.Add(gap);
                    placedKeys.Add(m.Key); // listed once
                }
            }
        }

        static void PlaceOnSheet(Worksheet sheet, int sheetIndex, Dictionary<string, List<(int Row, int Col, string Text)>> index,
            TemplateSheet ts, List<Placed> placed, List<Gap> gaps)
        {
            // where each label is in this file
            var candidates = new Dictionary<Anchor, List<(int Row, int Col, string Text)>>();
            foreach (Anchor a in ts.Anchors)
            {
                candidates[a] = Find(index, a.Canon);
            }

            // the shift most labels agree on (0,0 for a file laid out like the template)
            var votes = new Dictionary<(int, int), int>();
            foreach (var kv in candidates)
            {
                foreach (var shift in kv.Value.Select(c => (c.Row - kv.Key.Row, c.Col - kv.Key.Col)).Distinct())
                {
                    votes[shift] = votes.TryGetValue(shift, out int n) ? n + 1 : 1;
                }
            }
            (int dr, int dc) common = votes.Count == 0 ? (0, 0)
                : votes.OrderByDescending(v => v.Value).ThenBy(v => Math.Abs(v.Key.Item1) + Math.Abs(v.Key.Item2)).First().Key;

            var chosen = new Dictionary<Anchor, (int Row, int Col, string Text)?>();
            foreach (var kv in candidates)
            {
                Anchor a = kv.Key;
                int expectRow = a.Row + common.dr, expectCol = a.Col + common.dc;
                var best = kv.Value
                    .Select(c => (c, d: Math.Abs(c.Row - expectRow) + Math.Abs(c.Col - expectCol)))
                    .Where(x => Math.Abs(x.c.Row - expectRow) <= MaxShift && Math.Abs(x.c.Col - expectCol) <= MaxShift)
                    .OrderBy(x => x.d)
                    .Select(x => ((int Row, int Col, string Text)?)x.c)
                    .FirstOrDefault();
                chosen[a] = best;
            }

            foreach (var m in ts.Markers.OrderBy(m => m.Key))
            {
                Anchor a = ts.AnchorOf[m.Key];
                int dr, dc;
                string label, card;
                if (a == null)
                {
                    if (votes.Count == 0)
                    {
                        gaps.Add(NewGap(ts, m.Key, sheet.Name));
                        continue;
                    }
                    (dr, dc) = common;
                    label = DisplayOf(ts, m.Key);
                    card = "same place as in the template";
                }
                else
                {
                    var c = chosen[a];
                    bool freeText = m.Key.StartsWith("F_", StringComparison.OrdinalIgnoreCase) && !a.Canon.StartsWith("#");
                    if (c == null && freeText && votes.Count > 0)
                    {
                        // The text beside the field is not a real label but the form's own wording
                        // (the title next to "PEDOMAN MUTU", which old files word differently -
                        // Hendra 2026-12-15): the other labels of the sheet fix the layout, so the
                        // field goes to the same place as in the template.
                        (dr, dc) = common;
                        label = DisplayOf(ts, m.Key);
                        card = "same place as in the template";
                    }
                    else if (c == null)
                    {
                        string missing = DisplayOf(ts, m.Key);
                        if (!gaps.Any(g => g.Label == missing && g.Sheet == sheet.Name))
                        {
                            Gap gap = NewGap(ts, m.Key, sheet.Name);
                            // what the file has where the label should be (the other labels fix the
                            // layout), so the message can say "di file tertulis ..." (2026-12-15)
                            if (votes.Count > 0) gap.FileText = TextAt(sheet, a.Row + common.dr, a.Col + common.dc);
                            gaps.Add(gap);
                        }
                        continue;
                    }
                    else
                    {
                        dr = c.Value.Row - a.Row;
                        dc = c.Value.Col - a.Col;
                        label = c.Value.Text;
                        card = !m.Key.StartsWith("F_", StringComparison.OrdinalIgnoreCase) || Canon(label).StartsWith("#")
                            ? Quoted(label) : "next to " + Quoted(label);
                    }
                }

                CellRange r = m.Value;
                int top = r.TopRowIndex + dr, left = r.LeftColumnIndex + dc;
                int bottom = r.BottomRowIndex + dr, right = r.RightColumnIndex + dc;
                if (top < 0 || left < 0)
                {
                    gaps.Add(NewGap(ts, m.Key, sheet.Name));
                    continue;
                }

                placed.Add(new Placed
                {
                    Key = m.Key.ToUpperInvariant(),
                    Sheet = sheet.Name,
                    SheetIndex = sheetIndex,
                    Reference = Reference(top, left, bottom, right),
                    Label = label,
                    Moved = dr != 0 || dc != 0,
                    Card = card,
                });
            }
        }

        /// <summary>
        /// The template sheet this sheet is a copy of: the same name ("ISI", "ISI (2)"), otherwise
        /// the one most of whose labels are on it.
        /// </summary>
        static TemplateSheet MatchSheet(Worksheet sheet, Dictionary<string, List<(int Row, int Col, string Text)>> index,
            List<TemplateSheet> templateSheets, HashSet<string> unmarkedNames, out bool byName)
        {
            string name = SheetCanon(sheet.Name);
            TemplateSheet named = templateSheets.FirstOrDefault(t => SheetCanon(t.Sheet.Name) == name);
            byName = named != null;
            if (named != null) return named;
            if (unmarkedNames.Contains(name)) return null;

            TemplateSheet best = null;
            double bestScore = 0;
            foreach (TemplateSheet ts in templateSheets)
            {
                var anchors = ts.Anchors;
                if (anchors.Count < 2) continue;
                int found = anchors.Count(a => Find(index, a.Canon).Count > 0);
                double score = (double)found / anchors.Count;
                if (found >= 2 && score >= 0.6 && score > bestScore)
                {
                    best = ts;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>The text of a cell (its merge anchor), or null when empty / out of the sheet.</summary>
        static string TextAt(Worksheet sheet, int row, int col)
        {
            if (row < 0 || col < 0) return null;
            Cell cell = TemplateMarkerService.ResolveMergeAnchor(sheet[row, col]);
            if (cell.Value.IsEmpty) return null;
            string text = TemplateMarkerService.CleanText(cell.DisplayText)?.Trim();
            return string.IsNullOrWhiteSpace(text) || text.Length > MaxLabelLength ? null : text;
        }

        // ===================================================================
        // Approval sheet of the template (mode SHEET, Hendra 2026-12-15)
        // ===================================================================

        /// <summary>
        /// The template's own approval sheet: the one sheet with signature markers (DCS_SIGN_*), when the
        /// template has more sheets and it is not the first (PDM, PRO: "LEMBAR PENGESAHAN"). Null when the
        /// signature boxes are part of the form.
        /// </summary>
        public static string ApprovalSheetName(Workbook template)
        {
            if (template.Worksheets.Count < 2) return null;
            var signed = template.Worksheets
                .Where(ws => TemplateMarkerService.Collect(template, ws).Keys.Any(k => k.StartsWith("SIGN_", StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (signed.Count != 1 || signed[0].Index == 0) return null;
            return signed[0].Name;
        }

        /// <summary>The same for a template file (null when there is none or it cannot be read).</summary>
        public static string ApprovalSheetName(string templatePath)
        {
            if (templatePath == null || !File.Exists(templatePath)) return null;
            try
            {
                using var template = new Workbook();
                template.LoadDocument(templatePath);
                return ApprovalSheetName(template);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>The file's own approval sheet: the same name, or "Lembar Pengesahan" written near the top.</summary>
        static bool IsApprovalSheetOf(Worksheet sheet, string approvalSheetName)
        {
            if (SheetCanon(sheet.Name) == SheetCanon(approvalSheetName)) return true;
            string wanted = Canon(approvalSheetName);
            CellRange used = sheet.GetUsedRange();
            if (used == null) return false;
            int lastRow = Math.Min(used.BottomRowIndex, used.TopRowIndex + 15);
            int lastCol = Math.Min(used.RightColumnIndex, used.LeftColumnIndex + 60);
            for (int r = used.TopRowIndex; r <= lastRow; r++)
            {
                for (int c = used.LeftColumnIndex; c <= lastCol; c++)
                {
                    Cell cell = sheet.Cells[r, c];
                    if (cell.Value.IsEmpty || !cell.Value.IsText) continue;
                    string t = Canon(TemplateMarkerService.CleanText(cell.Value.TextValue));
                    if (t == wanted || t == "lembar pengesahan") return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Puts the template's approval sheet into <paramref name="workbook"/> (the file being printed):
        /// in place of the file's own approval sheet, or after the first sheet when it has none. Its
        /// content, formats, merges, pictures and page setup are copied, formulas pointing at other
        /// sheets of the template are replaced by their values, and its DCS_ markers are added, so the
        /// usual marker path fills in the data and signatures. Returns false when the template has no
        /// approval sheet of its own. Only the workbook in memory changes, not the stored file.
        /// </summary>
        public static bool InsertApprovalSheet(Workbook workbook, string templatePath)
        {
            if (templatePath == null || !File.Exists(templatePath)) return false;
            using var template = new Workbook();
            template.LoadDocument(templatePath);
            string name = ApprovalSheetName(template);
            if (name == null) return false;
            template.Calculate();
            Worksheet source = template.Worksheets[name];

            int position = Math.Min(1, workbook.Worksheets.Count);
            Worksheet own = workbook.Worksheets.FirstOrDefault(ws => IsApprovalSheetOf(ws, name));
            if (own != null)
            {
                position = own.Index;
                workbook.Worksheets.Remove(own);
            }
            string newName = name;
            for (int n = 2; workbook.Worksheets.Any(ws => string.Equals(ws.Name, newName, StringComparison.OrdinalIgnoreCase)); n++)
                newName = name + " (" + n + ")";

            Worksheet target = workbook.Worksheets.Insert(position, newName);
            target.CopyFrom(source);

            // a formula into another sheet of the template (e.g. ='COVER REV'!H5) has nothing to point
            // at here: keep its value
            CellRange used = source.GetUsedRange();
            if (used != null)
            {
                for (int r = used.TopRowIndex; r <= used.BottomRowIndex; r++)
                {
                    for (int c = used.LeftColumnIndex; c <= used.RightColumnIndex; c++)
                    {
                        Cell from = source.Cells[r, c];
                        if (from.HasFormula && from.Formula.Contains('!'))
                            target.Cells[r, c].Value = from.Value;
                    }
                }
            }

            // page setup (CopyFrom copies the cells; the print settings are set here to be sure)
            target.ActiveView.Orientation = source.ActiveView.Orientation;
            target.ActiveView.PaperKind = source.ActiveView.PaperKind;
            target.ActiveView.Margins.Left = source.ActiveView.Margins.Left;
            target.ActiveView.Margins.Right = source.ActiveView.Margins.Right;
            target.ActiveView.Margins.Top = source.ActiveView.Margins.Top;
            target.ActiveView.Margins.Bottom = source.ActiveView.Margins.Bottom;
            DefinedName printArea = source.DefinedNames.FirstOrDefault(dn => string.Equals(dn.Name, "_xlnm.Print_Area", StringComparison.OrdinalIgnoreCase));
            string area = printArea?.RefersTo;
            if (!string.IsNullOrEmpty(area) && area.Contains('!'))
            {
                try { target.SetPrintRange(target.Range[area.Substring(area.LastIndexOf('!') + 1).Replace("$", "")]); }
                catch { /* keep the copied sheet's own print setup */ }
            }

            foreach (var m in TemplateMarkerService.Collect(template, source))
            {
                string markerName = TemplateMarkerService.Prefix + m.Key.ToUpperInvariant();
                if (target.DefinedNames.Any(dn => string.Equals(dn.Name, markerName, StringComparison.OrdinalIgnoreCase))) continue;
                CellRange r = m.Value;
                target.DefinedNames.Add(markerName, "=" + Quote(target.Name) + "!"
                    + Reference(r.TopRowIndex, r.LeftColumnIndex, r.BottomRowIndex, r.RightColumnIndex));
            }
            return true;
        }

        static string SheetCanon(string name) =>
            Regex.Replace((name ?? "").Trim().ToLowerInvariant(), @"\s*\(\d+\)$", "").Replace(" ", "");

        /// <summary>
        /// The label that locates a marker: for a field, the text to its left in the same row; for a
        /// signature box (SIGN/NAME/TITLE), the heading above the box's signature area.
        /// </summary>
        static Anchor AnchorFor(Worksheet sheet, Dictionary<string, CellRange> markers, string key)
        {
            string k = key.ToUpperInvariant();
            if (k.StartsWith("F_")) return LeftLabel(sheet, markers[key]) ?? HeadingAbove(sheet, markers[key]);

            string box = Regex.Replace(k, "^(SIGN|NAME|TITLE)_", "");
            CellRange area = markers.TryGetValue("SIGN_" + box, out CellRange sign) ? sign : markers[key];
            return HeadingAbove(sheet, area) ?? LeftLabel(sheet, area);
        }

        static Anchor LeftLabel(Worksheet sheet, CellRange range)
        {
            CellRange box = TemplateMarkerService.ExpandToMergedArea(sheet, range);
            int row = box.TopRowIndex;
            for (int c = box.LeftColumnIndex - 1; c >= Math.Max(0, box.LeftColumnIndex - 12); c--)
            {
                Anchor a = AnchorAt(sheet, row, c);
                if (a != null) return a;
            }
            return null;
        }

        static Anchor HeadingAbove(Worksheet sheet, CellRange range)
        {
            CellRange box = TemplateMarkerService.ExpandToMergedArea(sheet, range);
            for (int r = box.TopRowIndex - 1; r >= Math.Max(0, box.TopRowIndex - 10); r--)
            {
                for (int c = box.LeftColumnIndex; c <= box.RightColumnIndex; c++)
                {
                    Anchor a = AnchorAt(sheet, r, c);
                    if (a != null) return a;
                }
            }
            return null;
        }

        static Anchor AnchorAt(Worksheet sheet, int row, int col)
        {
            Cell cell = TemplateMarkerService.ResolveMergeAnchor(sheet[row, col]);
            if (cell.Value.IsEmpty) return null;
            string text = TemplateMarkerService.CleanText(cell.DisplayText);
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLabelLength) return null;
            string canon = Canon(text);
            if (canon.Length < 2 || !Regex.IsMatch(canon, "[a-z#]")) return null;   // a number or a date is a value, not a label
            return new Anchor { Text = text.TrimEnd(':').Trim(), Canon = canon, Row = cell.RowIndex, Col = cell.ColumnIndex };
        }

        /// <summary>Text cells of a sheet by their canonical text (values sit in the top-left cell of a merge).</summary>
        static Dictionary<string, List<(int Row, int Col, string Text)>> TextIndex(Worksheet sheet)
        {
            var index = new Dictionary<string, List<(int, int, string)>>();
            CellRange used = sheet.GetUsedRange();
            if (used == null) return index;
            int lastRow = Math.Min(used.BottomRowIndex, used.TopRowIndex + MaxRows);
            int lastCol = Math.Min(used.RightColumnIndex, used.LeftColumnIndex + MaxCols);
            for (int r = used.TopRowIndex; r <= lastRow; r++)
            {
                for (int c = used.LeftColumnIndex; c <= lastCol; c++)
                {
                    Cell cell = sheet.Cells[r, c];
                    if (cell.Value.IsEmpty || !cell.Value.IsText) continue;
                    string text = TemplateMarkerService.CleanText(cell.Value.TextValue);
                    if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLabelLength) continue;
                    string canon = Canon(text);
                    if (canon.Length == 0) continue;
                    if (!index.TryGetValue(canon, out var list)) index[canon] = list = new List<(int, int, string)>();
                    list.Add((r, c, text.TrimEnd(':').Trim()));
                }
            }
            return index;
        }

        static List<(int Row, int Col, string Text)> Find(Dictionary<string, List<(int Row, int Col, string Text)>> index, string canon) =>
            index.TryGetValue(canon, out var list) ? list : new List<(int, int, string)>();

        // ===================================================================
        // Label text
        // ===================================================================

        // Old forms word the same label in several ways; each group counts as one label.
        static readonly (Regex Pattern, string Canon)[] Synonyms =
        {
            (new Regex(@"^(no|nomor|nomer|doc|document|dokumen)( dok| dokumen| doc| document)?( no| number| nomor)?$"), "#docno"),
            (new Regex(@"^(tgl|tanggal|date)( of)? (revisi|rev|revision)$|^revision date$|^rev date$"), "#revdate"),
            (new Regex(@"^(tgl|tanggal|date)( of)? (terbit|dikeluarkan|berlaku|efektif|issued|issue|effective|keluar)$|^(issue|issued|effective) date$"), "#issuedate"),
            (new Regex(@"^(no |nomor |revisi ke|rev no|revision no)?(revisi|rev|revision)( no| ke)?$"), "#revno"),
            (new Regex(@"^(judul|title|judul dokumen|nama dokumen|document title|document name)$"), "#title"),
            (new Regex(@"^(dibuat|disusun|prepared|made)( oleh| by)?$"), "#made"),
            (new Regex(@"^(diperiksa|dicek|checked|reviewed)( oleh| by)?$"), "#checked"),
            (new Regex(@"^(disetujui|disahkan|approved)( oleh| by)?$"), "#approved"),
            (new Regex(@"^(diketahui|mengetahui|acknowledged)( oleh| by)?$"), "#known"),
            (new Regex(@"^(halaman|hal|page)$"), "#page"),
            // the heading of a signature box: the position, short or in full (Hendra 2026-12-15:
            // a PDM file wrote "Pembuat", "Departemen Head", "Executive Officer" where the template
            // has "PIC", "DEPT. HEAD", "EO")
            (new Regex(@"^(pic|pembuat|penyusun|person in charge)$"), "#pos-pic"),
            (new Regex(@"^(staff|staf)$"), "#pos-staff"),
            (new Regex(@"^((sec|sect|section|seksi|seksie)( head)?|kasie|kasi|section manager)$"), "#pos-sechead"),
            (new Regex(@"^((dept|departemen|department|departement) ?(head|manager)|kadept|kepala departemen|manager)$"), "#pos-depthead"),
            (new Regex(@"^((div|divisi|division) ?(head|manager)|kadiv|kepala divisi|general manager|gm)$"), "#pos-divhead"),
            (new Regex(@"^(eo|executive officer|exec officer)$"), "#pos-eo"),
            (new Regex(@"^(direktur|director|dir)$"), "#pos-direktur"),
            (new Regex(@"^(presdir|presiden direktur|president director|presiden director|president direktur)$"), "#pos-presdir"),
        };

        static string Canon(string text)
        {
            string t = (text ?? "").ToLowerInvariant();
            t = Regex.Replace(t, @"[^\p{L}\p{N}]+", " ").Trim();
            // a label with the old value typed after it ("Revisi : 0", "Revisi : 3") is the same label
            t = Regex.Replace(t, @"^(\p{L}[\p{L} ]*?) \d+$", "$1");
            foreach (var (pattern, canon) in Synonyms)
            {
                if (pattern.IsMatch(t)) return canon;
            }
            return t;
        }

        static string Quoted(string text) => "“" + text + "”";

        static Gap NewGap(TemplateSheet ts, string key, string sheet) =>
            new Gap { Label = DisplayOf(ts, key), Card = CardOf(ts, key), Sheet = sheet };

        // DisplayOf in English, for the card in the form
        static string CardOf(TemplateSheet ts, string key)
        {
            Anchor a = ts.AnchorOf.TryGetValue(key, out Anchor x) ? x : null;
            string k = key.ToUpperInvariant();
            if (k.StartsWith("F_"))
            {
                if (a == null) return FieldName(k);
                return a.Canon.StartsWith("#") ? Quoted(a.Text) : FieldName(k) + " (next to " + Quoted(a.Text) + ")";
            }
            return "Signature box " + (a != null ? Quoted(a.Text) : Regex.Replace(k, "^(SIGN|NAME|TITLE)_", ""));
        }

        static string DisplayOf(TemplateSheet ts, string key)
        {
            Anchor a = ts.AnchorOf.TryGetValue(key, out Anchor x) ? x : null;
            string k = key.ToUpperInvariant();
            if (k.StartsWith("F_"))
            {
                string field = k.Substring(2) switch
                {
                    "DOCUMENT_CODE" => "No. Dokumen",
                    "DOCUMENT_TRANSACTION_NAME" => "Judul dokumen",
                    "REVISION" => "No. Revisi",
                    "DOCUMENT_DATE" => "Tgl. Revisi",
                    "DOCUMENT_REVISION_0_DATE" => "Tgl. Dikeluarkan",
                    "DEPARTMENT_NAME" => "Departemen",
                    "SECTION_NAME" => "Seksi",
                    string other => other,
                };
                if (a == null) return field;
                // a real label ("Tgl. Revisi") is named as it is; other text beside the cell (the
                // form name "PROSEDUR" next to the title) says which field it was looking for
                return a.Canon.StartsWith("#") ? "\"" + a.Text + "\"" : field + " (di samping \"" + a.Text + "\")";
            }
            string box = Regex.Replace(k, "^(SIGN|NAME|TITLE)_", "");
            return "kotak tanda tangan " + (a != null ? "\"" + a.Text + "\"" : box);
        }

        // ===================================================================
        // Writing the file
        // ===================================================================

        /// <summary>
        /// The uploaded file with the markers added. An .xlsx gets the names written straight into
        /// xl/workbook.xml, so nothing else of the file changes; an .xls (binary) is saved again
        /// through DevExpress.
        /// </summary>
        public static byte[] Save(byte[] original, string extension, Workbook marked, Result result)
        {
            if (string.Equals(extension, ".xlsx", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    byte[] injected = InjectNames(original, result.Placed);
                    using var check = new Workbook();
                    using (var ms = new MemoryStream(injected)) check.LoadDocument(ms, DocumentFormat.Xlsx);
                    int found = check.Worksheets.Sum(ws => TemplateMarkerService.Collect(check, ws).Count);
                    if (found >= result.Placed.Count) return injected;
                }
                catch
                {
                    // fall back to a DevExpress save below
                }
            }

            using var output = new MemoryStream();
            marked.SaveDocument(output, string.Equals(extension, ".xlsx", StringComparison.OrdinalIgnoreCase) ? DocumentFormat.Xlsx : DocumentFormat.Xls);
            return output.ToArray();
        }

        static byte[] InjectNames(byte[] original, IEnumerable<Placed> placed)
        {
            using var ms = new MemoryStream();
            ms.Write(original, 0, original.Length);
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, true))
            {
                ZipArchiveEntry entry = zip.GetEntry("xl/workbook.xml") ?? throw new InvalidOperationException("xl/workbook.xml not found");
                XDocument doc;
                using (Stream s = entry.Open()) doc = XDocument.Load(s);
                XNamespace ns = doc.Root.Name.Namespace;

                XElement names = doc.Root.Element(ns + "definedNames");
                if (names == null)
                {
                    names = new XElement(ns + "definedNames");
                    XElement after = doc.Root.Element(ns + "externalReferences") ?? doc.Root.Element(ns + "functionGroups") ?? doc.Root.Element(ns + "sheets")
                        ?? throw new InvalidOperationException("sheets not found");
                    after.AddAfterSelf(names);
                }
                foreach (Placed p in placed)
                {
                    names.Add(new XElement(ns + "definedName",
                        new XAttribute("name", TemplateMarkerService.Prefix + p.Key),
                        new XAttribute("localSheetId", p.SheetIndex),
                        Quote(p.Sheet) + "!" + p.Reference));
                }

                entry.Delete();
                ZipArchiveEntry replaced = zip.CreateEntry("xl/workbook.xml", CompressionLevel.Optimal);
                using Stream w = replaced.Open();
                doc.Save(w, SaveOptions.DisableFormatting);
            }
            return ms.ToArray();
        }

        static string Quote(string sheetName) => "'" + sheetName.Replace("'", "''") + "'";

        static string Reference(int top, int left, int bottom, int right)
        {
            string a = "$" + Column(left) + "$" + (top + 1);
            return top == bottom && left == right ? a : a + ":$" + Column(right) + "$" + (bottom + 1);
        }

        static string Column(int index)
        {
            string s = "";
            for (int n = index + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
            return s;
        }

        /// <summary>What a marker is, for the card in the form ("Revision Date", "Signature: Dibuat Oleh").</summary>
        public static string FieldName(string key)
        {
            string k = key.ToUpperInvariant();
            if (k.StartsWith("F_"))
            {
                return k.Substring(2) switch
                {
                    "DOCUMENT_CODE" => "Document No",
                    "DOCUMENT_TRANSACTION_NAME" => "Title",
                    "REVISION" => "Revision No",
                    "DOCUMENT_DATE" => "Revision Date",
                    "DOCUMENT_REVISION_0_DATE" => "Issue Date",
                    "DEPARTMENT_NAME" => "Department",
                    "SECTION_NAME" => "Section",
                    "NEXT_REVIEW_DATE" => "Next Review Date",
                    string other => other,
                };
            }
            if (k.StartsWith("SIGN_")) return "Signature";
            if (k.StartsWith("NAME_")) return "Name";
            if (k.StartsWith("TITLE_")) return "Position";
            return k;
        }
    }
}
