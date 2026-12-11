using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Text.RegularExpressions;
using DevExpress.Spreadsheet;
using DMS.Models.DB;

namespace DMS.Services
{
    /// <summary>
    /// Penanda pengesahan berbasis Named Range "DCS_" di file Excel template/dokumen
    /// (opsi B, keputusan Hendra 2026-11-06). Posisi field & kotak tanda tangan dibaca
    /// dari file itu sendiri, bukan dari koordinat ROW/COL di TB_M_EXCEL_TEMPLATE, jadi
    /// template boleh digeser/diganti tanpa mengubah database atau kode.
    ///
    /// Konvensi nama (scope Workbook ATAU Sheet, dua-duanya dibaca):
    ///   DCS_F_&lt;PROPERTI&gt;   isi field DocumentMaintenance (mis. DCS_F_DOCUMENT_CODE).
    ///                       Properti tanggal diformat dd-MMM-yy (id-ID), kosong = "-".
    ///   DCS_SIGN_&lt;KOTAK&gt;   area gambar tanda tangan
    ///   DCS_NAME_&lt;KOTAK&gt;   baris nama    (opsional - tidak ada = nama tidak dicetak)
    ///   DCS_TITLE_&lt;KOTAK&gt;  baris jabatan (opsional - tidak ada = jabatan tidak dicetak)
    /// KOTAK: DIBUAT | DIPERIKSA (=STEP1) | DISETUJUI (=STEP2) | STEP&lt;n&gt; | LAST |
    ///        POS&lt;POSITION_ID&gt; (kotak khusus jabatan, mis. POS3 = Dept. Head).
    /// </summary>
    public static class TemplateMarkerService
    {
        public const string Prefix = "DCS_";

        // SPR (SIPOCORR) keeps its own hard-coded signature layout and the ROW/COL rows in
        // TB_M_EXCEL_TEMPLATE. Every other document type must carry DCS_ markers.
        public const int SprDocumentId = 15;

        public static bool RequiresMarkers(int? documentId) => documentId != SprDocumentId;

        /// <summary>True when the Excel file at <paramref name="path"/> has the marker DCS_&lt;key&gt; on any sheet.</summary>
        public static bool FileHasMarker(string path, string key)
        {
            try
            {
                using var workbook = new Workbook();
                workbook.LoadDocument(path);
                string name = Prefix + key;
                if (workbook.DefinedNames.Any(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase))) return true;
                return workbook.Worksheets.Any(ws => ws.DefinedNames.Any(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception)
            {
                return false;
            }
        }

        public const string MissingMarkersMessage =
            "File Excel ini belum memiliki penanda pengesahan (Name berawalan DCS_), sehingga data dokumen dan tanda tangan tidak bisa dicetak. "
            + "Unduh template terbaru dari Template Center, salin isi dokumen ke template tersebut, lalu upload ulang.";

        public const string TemplateMissingMarkersMessage =
            "Template belum memiliki penanda pengesahan (Name berawalan DCS_). Pasang penanda DCS_ di Name Manager Excel terlebih dahulu, "
            + "minimal DCS_SIGN_... untuk kotak tanda tangan dan DCS_F_... untuk data dokumen.";

        static readonly string[] BoxPartPrefixes = { "SIGN_", "NAME_", "TITLE_" };
        static readonly Regex BoxKeyPattern = new Regex(@"^(DIBUAT|DIPERIKSA|DISETUJUI|LAST|STEP[1-9][0-9]?|POS[0-9]+)$", RegexOptions.IgnoreCase);

        // Field yang dianjurkan ada di setiap template (header dokumen).
        static readonly string[] RecommendedFields = { "DOCUMENT_CODE", "DOCUMENT_TRANSACTION_NAME", "REVISION", "DOCUMENT_DATE" };

        // ===================================================================
        // Deteksi & pengumpulan penanda
        // ===================================================================

        public static bool HasMarkers(Workbook workbook)
        {
            if (workbook.DefinedNames.Any(dn => IsDcsName(dn.Name))) return true;
            return workbook.Worksheets.Any(ws => ws.DefinedNames.Any(dn => IsDcsName(dn.Name)));
        }

        static bool IsDcsName(string name) => name != null && name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Penanda DCS_ yang menunjuk ke sheet ini, key = nama tanpa prefix "DCS_".
        /// Penanda rusak (#REF! karena sel targetnya dihapus) dilewati.
        /// </summary>
        public static Dictionary<string, CellRange> Collect(Workbook workbook, Worksheet sheet)
        {
            var markers = new Dictionary<string, CellRange>(StringComparer.OrdinalIgnoreCase);

            void CollectFrom(IEnumerable<DefinedName> names)
            {
                foreach (DefinedName dn in names)
                {
                    if (!IsDcsName(dn.Name)) continue;
                    CellRange range = TryGetRange(dn);
                    if (range == null || !string.Equals(range.Worksheet.Name, sheet.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    markers[dn.Name.Substring(Prefix.Length)] = range;
                }
            }

            CollectFrom(workbook.DefinedNames);
            CollectFrom(sheet.DefinedNames); // scope sheet menimpa scope workbook bila namanya sama
            return markers;
        }

        static CellRange TryGetRange(DefinedName dn)
        {
            try
            {
                CellRange range = dn.Range;
                if (range == null) return null;
                int touch = range.TopRowIndex + range.LeftColumnIndex;
                return range;
            }
            catch
            {
                return null;
            }
        }

        // ===================================================================
        // Pemeriksaan template (dipakai saat upload template di Document Category)
        // ===================================================================

        public class Report
        {
            public bool HasMarkers { get; set; }
            public List<string> Errors { get; } = new List<string>();
            public List<string> Warnings { get; } = new List<string>();
            public List<string> Fields { get; } = new List<string>();      // mis. "DOCUMENT_CODE (COVER!AC8)"
            public List<string> Boxes { get; } = new List<string>();       // mis. "DIBUAT: tanda tangan, nama, jabatan (COVER)"
            public bool IsValid => Errors.Count == 0;
        }

        public static Report Analyze(Workbook workbook)
        {
            var report = new Report { HasMarkers = HasMarkers(workbook) };
            if (!report.HasMarkers) return report;

            // Penanda rusak & penanda ganda (nama sama di dua sheet berbeda tidak masalah,
            // tapi dicatat supaya pemilik template sadar).
            var allNames = workbook.DefinedNames.Cast<DefinedName>()
                .Concat(workbook.Worksheets.SelectMany(ws => ws.DefinedNames.Cast<DefinedName>()))
                .Where(dn => IsDcsName(dn.Name))
                .ToList();

            foreach (DefinedName dn in allNames.Where(dn => TryGetRange(dn) == null))
            {
                report.Errors.Add($"Penanda {dn.Name} rusak (sel tujuannya sudah dihapus). Hapus lalu buat ulang penanda ini di Excel.");
            }

            var fieldsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var boxParts = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var boxSheets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (Worksheet sheet in workbook.Worksheets)
            {
                foreach (KeyValuePair<string, CellRange> marker in Collect(workbook, sheet))
                {
                    string key = marker.Key.ToUpperInvariant();
                    string where = $"{sheet.Name}!{marker.Value.GetReferenceA1()}";

                    if (key.StartsWith("F_"))
                    {
                        string property = key.Substring(2);
                        if (FindProperty(property) == null)
                        {
                            report.Errors.Add($"Penanda DCS_{key} tidak dikenal: field \"{property}\" tidak ada di data dokumen. Periksa ejaan nama penanda.");
                            continue;
                        }
                        fieldsSeen.Add(property);
                        report.Fields.Add($"{property} ({where})");
                        continue;
                    }

                    string part = BoxPartPrefixes.FirstOrDefault(p => key.StartsWith(p));
                    if (part == null)
                    {
                        report.Errors.Add($"Penanda DCS_{key} tidak dikenal. Gunakan DCS_F_..., DCS_SIGN_..., DCS_NAME_... atau DCS_TITLE_...");
                        continue;
                    }

                    string boxKey = key.Substring(part.Length);
                    if (!BoxKeyPattern.IsMatch(boxKey))
                    {
                        report.Errors.Add($"Penanda DCS_{key}: kotak \"{boxKey}\" tidak dikenal. Gunakan DIBUAT, DIPERIKSA, DISETUJUI, STEP1..n, LAST, atau POS<id jabatan>.");
                        continue;
                    }

                    if (!boxParts.ContainsKey(boxKey))
                    {
                        boxParts[boxKey] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        boxSheets[boxKey] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    }
                    boxParts[boxKey].Add(part.TrimEnd('_'));
                    boxSheets[boxKey].Add(sheet.Name);
                }
            }

            foreach (KeyValuePair<string, HashSet<string>> box in boxParts.OrderBy(b => BoxSortOrder(b.Key)))
            {
                var parts = new List<string>();
                if (box.Value.Contains("SIGN")) parts.Add("tanda tangan");
                if (box.Value.Contains("NAME")) parts.Add("nama");
                if (box.Value.Contains("TITLE")) parts.Add("jabatan");
                report.Boxes.Add($"{box.Key}: {string.Join(", ", parts)} ({string.Join(", ", boxSheets[box.Key])})");

                if (!box.Value.Contains("SIGN"))
                {
                    report.Warnings.Add($"Kotak {box.Key} punya penanda nama/jabatan tetapi tidak punya DCS_SIGN_{box.Key}, jadi gambar tanda tangan tidak akan tercetak di kotak ini.");
                }
            }

            if (!boxParts.Values.Any(p => p.Contains("SIGN")))
            {
                report.Errors.Add("Template belum punya kotak tanda tangan sama sekali (minimal satu penanda DCS_SIGN_..., mis. DCS_SIGN_DIBUAT).");
            }
            else if (!boxParts.ContainsKey("DIBUAT") && !boxParts.Keys.Any(k => k.StartsWith("POS", StringComparison.OrdinalIgnoreCase)))
            {
                report.Warnings.Add("Tidak ada kotak DIBUAT (pembuat dokumen). Tanda tangan pembuat tidak akan tercetak.");
            }

            foreach (string field in RecommendedFields.Where(f => !fieldsSeen.Contains(f)))
            {
                report.Warnings.Add($"Field {field} belum diberi penanda (DCS_F_{field}), jadi tidak akan terisi otomatis.");
            }

            try
            {
                AddWidthWarnings(workbook, report);
            }
            catch
            {
                // the width check is advice only: it must never block an upload
            }

            return report;
        }

        // ===================================================================
        // Cek lebar sel (Hendra 2026-11-27): a date or number wider than its cell prints as
        // ##### in Excel and in the PDF, and a document number too wide is cut off. Each
        // DCS_F_ cell is tried with the longest value it can get; too narrow -> a warning, so
        // Document Control widens the column in the template before anyone prints with it.
        // ===================================================================

        /// <summary>Longest realistic value per field. Text fields not listed are not checked (titles wrap).</summary>
        static readonly Dictionary<string, string> WidthSampleText = new(StringComparer.OrdinalIgnoreCase)
        {
            ["DOCUMENT_CODE"] = "HMMI/SOP-QPA-00/001",
            ["DEPARTMENT_CODE"] = "QPA",
        };

        /// <summary>The widest date: two-digit day, September (the longest month name).</summary>
        static readonly DateTime WidthSampleDate = new DateTime(DateTime.Today.Year, 9, 28);

        /// <summary>A cell too narrow for the value it gets.</summary>
        public class WidthIssue
        {
            public string Field { get; set; }       // DOCUMENT_DATE
            public string Label { get; set; }       // the label beside it in the file, e.g. "Tgl. Revisi"
            public string Sheet { get; set; }
            public string Cell { get; set; }        // AK10:AN10
            public string Sample { get; set; }      // 28-September-2026
            public int NeededPx { get; set; }
            public int WidthPx { get; set; }
            public bool IsNumber { get; set; }      // true: prints #####; false: cut off
        }

        /// <summary>Field names for a cell without a label beside it.</summary>
        static readonly Dictionary<string, string> FieldDisplayNames = new(StringComparer.OrdinalIgnoreCase)
        {
            ["DOCUMENT_CODE"] = "Document No",
            ["DOCUMENT_DATE"] = "Revision Date",
            ["DOCUMENT_REVISION_0_DATE"] = "Issue Date",
            ["REVISION"] = "Revision No",
            ["DEPARTMENT_CODE"] = "Department",
            ["NEXT_REVIEW_DATE"] = "Next Review Date",
        };

        /// <summary>
        /// The same check for a document file uploaded in Document Maintenance: the approval sheet
        /// is printed from that file, not from the category template, so a column narrowed or a
        /// date format changed there (e.g. dd-mmmm-yyyy) prints ##### too. Advice only.
        /// </summary>
        public static List<WidthIssue> WidthIssues(Workbook workbook)
        {
            try
            {
                return HasMarkers(workbook) ? CollectWidthIssues(workbook) : new List<WidthIssue>();
            }
            catch
            {
                return new List<WidthIssue>();   // advice only
            }
        }

        // Document Master (Document Control): one technical line per cell, sizes included.
        static void AddWidthWarnings(Workbook workbook, Report report)
        {
            foreach (WidthIssue x in CollectWidthIssues(workbook))
            {
                string where = $"{x.Sheet}!{x.Cell}";
                bool isDate = x.Field.Contains("DATE", StringComparison.OrdinalIgnoreCase);
                if (isDate)
                {
                    // dates are shrunk to fit (2026-11-27); a warning means the date would be tiny
                    report.Warnings.Add($"Sel {x.Field} ({where}) terlalu sempit: tanggal \"{x.Sample}\" (format dd-mm-yyyy) butuh ±{x.NeededPx} px, tersedia {x.WidthPx} px, sehingga hurufnya akan dikecilkan di bawah 7 pt dan sulit dibaca. Perlebar kolomnya.");
                    continue;
                }
                report.Warnings.Add(x.IsNumber
                    ? $"Sel {x.Field} ({where}) terlalu sempit: nilai seperti \"{x.Sample}\" butuh ±{x.NeededPx} px, tersedia {x.WidthPx} px, sehingga akan tercetak #####. Perlebar kolomnya atau kecilkan hurufnya."
                    : $"Sel {x.Field} ({where}) terlalu sempit: nilai seperti \"{x.Sample}\" butuh ±{x.NeededPx} px, tersedia {x.WidthPx} px, sehingga akan terpotong. Perlebar kolomnya atau kecilkan hurufnya.");
            }
        }

        // The label written to the left of a cell in the same row ("Tgl. Revisi"), if any.
        static string LabelBeside(Worksheet sheet, CellRange box)
        {
            int row = box.TopRowIndex;
            for (int c = box.LeftColumnIndex - 1; c >= Math.Max(0, box.LeftColumnIndex - 12); c--)
            {
                Cell anchor = ResolveMergeAnchor(sheet[row, c]);
                string text = CleanText(anchor.DisplayText);
                if (string.IsNullOrWhiteSpace(text)) continue;
                text = text.Trim().TrimEnd(':').Trim();
                return text.Length is > 0 and <= 40 ? text : null;
            }
            return null;
        }

        static List<WidthIssue> CollectWidthIssues(Workbook workbook)
        {
            var issues = new List<WidthIssue>();
            DevExpress.Office.DocumentUnit previousUnit = workbook.Unit;
            workbook.Unit = DevExpress.Office.DocumentUnit.Point;
            using var bitmap = new Bitmap(1, 1);
            using Graphics graphics = Graphics.FromImage(bitmap);
            graphics.PageUnit = GraphicsUnit.Point;

            try
            {
                foreach (Worksheet sheet in workbook.Worksheets)
                {
                    foreach (KeyValuePair<string, CellRange> marker in Collect(workbook, sheet))
                    {
                        if (!marker.Key.StartsWith("F_", StringComparison.OrdinalIgnoreCase)) continue;
                        string field = marker.Key.Substring(2).ToUpperInvariant();
                        PropertyInfo property = FindProperty(field);
                        if (property == null) continue;
                        Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

                        CellRange box = ExpandToMergedArea(sheet, marker.Value);
                        Cell cell = sheet[box.TopRowIndex, box.LeftColumnIndex];
                        if (cell.Alignment.ShrinkToFit) continue;   // Excel shrinks it to fit by itself

                        string sample;
                        bool isNumber;
                        if (type == typeof(DateTime))
                        {
                            // Dates are printed dd-mm-yyyy and shrunk to fit (2026-11-27): only a
                            // cell so narrow that the date would end up tiny is worth a warning.
                            sample = WidthSampleDate.ToString(DateFormatNet);
                            double dateWidth = VisibleWidth(sheet, box);
                            if (dateWidth <= 0 || DateFitSize(cell, sample, dateWidth) >= DateReadableFontSize) continue;
                            isNumber = true;
                        }
                        else if (type == typeof(int) || type == typeof(long) || type == typeof(decimal) || type == typeof(double))
                        {
                            sample = "99";
                            isNumber = true;
                        }
                        else if (WidthSampleText.TryGetValue(field, out string text) && !cell.Alignment.WrapText)
                        {
                            sample = text;
                            isNumber = false;
                        }
                        else continue;
                        if (string.IsNullOrEmpty(sample)) continue;

                        double width = 0;
                        for (int c = box.LeftColumnIndex; c <= box.RightColumnIndex; c++)
                            if (sheet.Columns[c].Visible) width += sheet.Columns[c].Width;
                        if (width <= 0) continue;

                        using var font = new Font(string.IsNullOrEmpty(cell.Font.Name) ? "Arial" : cell.Font.Name,
                            (float)(cell.Font.Size > 0 ? cell.Font.Size : 10),
                            cell.Font.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
                        double needed = graphics.MeasureString(sample, font, int.MaxValue, StringFormat.GenericTypographic).Width + 4;
                        if (needed <= width) continue;

                        issues.Add(new WidthIssue
                        {
                            Field = field,
                            Label = LabelBeside(sheet, box) ?? (FieldDisplayNames.TryGetValue(field, out string name) ? name : field),
                            Sheet = sheet.Name,
                            Cell = box.GetReferenceA1(),
                            Sample = sample,
                            // pixels at 100% zoom, as the Excel column-width tooltip shows them
                            NeededPx = (int)Math.Ceiling(needed * 96 / 72),
                            WidthPx = (int)Math.Floor(width * 96 / 72),
                            IsNumber = isNumber,
                        });
                    }
                }
            }
            finally
            {
                workbook.Unit = previousUnit;
            }
            return issues;
        }

        static int BoxSortOrder(string key)
        {
            string k = key.ToUpperInvariant();
            if (k == "DIBUAT") return 0;
            if (k == "DIPERIKSA") return 1;
            if (k == "DISETUJUI") return 2;
            if (k.StartsWith("STEP")) return 10;
            if (k.StartsWith("POS")) return 20;
            return 30; // LAST
        }

        static PropertyInfo FindProperty(string name) =>
            typeof(DocumentMaintenance).GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);

        // ===================================================================
        // Penulisan
        // ===================================================================

        /// <summary>Isi kotak tanda tangan: siapa orangnya, dan apakah gambar tanda tangannya ditampilkan.</summary>
        public class BoxFill
        {
            public string FullName { get; set; }
            public string PositionName { get; set; }
            public string SignatureFullPath { get; set; }   // path lengkap file gambar, null = tanpa gambar
        }

        /// <summary>
        /// Tulis semua penanda di satu sheet. resolveBox dipanggil per kotak (key tanpa
        /// prefix SIGN_/NAME_/TITLE_, huruf besar); null = kotak tidak berlaku: area tanda
        /// tangan dikosongkan dan baris nama diisi "-".
        /// </summary>
        public static void Write(Workbook workbook, Worksheet sheet, DocumentMaintenance document, Func<string, BoxFill> resolveBox)
        {
            Dictionary<string, CellRange> markers = Collect(workbook, sheet);
            if (markers.Count == 0) return;

            foreach (KeyValuePair<string, CellRange> marker in markers.Where(m => m.Key.StartsWith("F_", StringComparison.OrdinalIgnoreCase)))
            {
                PropertyInfo property = FindProperty(marker.Key.Substring(2));
                if (property == null) continue;

                Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                object value = property.GetValue(document);
                Cell cell = ResolveMergeAnchor(sheet[marker.Value.TopRowIndex, marker.Value.LeftColumnIndex]);

                if (type == typeof(DateTime))
                {
                    // Revision Date of Rev. 0 (Hendra 2026-12-10): the first issue has not been revised
                    // yet, so it prints "-"; the Issue Date (DOCUMENT_REVISION_0_DATE) is filled as before.
                    if (property.Name == nameof(DocumentMaintenance.DOCUMENT_DATE) && (document.REVISION ?? 0) == 0)
                    {
                        SetValueBlackFont(cell, "-");
                        continue;
                    }

                    if (value is DateTime date)
                    {
                        // One date format on every approval sheet (Hendra 2026-11-27): dd-mm-yyyy,
                        // whatever format the cell has in the file (a dd-mmmm-yyyy cell printed
                        // "28-September-2026" as #####). Still a real date value; the font is
                        // made smaller when the date does not fit the cell, so never #####.
                        cell.Value = date;
                        cell.NumberFormat = DateFormat;
                        cell.Font.Color = Color.Black;
                        FitDateCell(workbook, sheet, ExpandToMergedArea(sheet, marker.Value), cell, date.ToString(DateFormatNet));
                    }
                    else
                    {
                        SetValueBlackFont(cell, "-");
                    }
                    continue;
                }

                if (value == null) continue;
                SetValueBlackFont(cell, value.ToString());
            }

            var boxKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in markers.Keys)
            {
                string part = BoxPartPrefixes.FirstOrDefault(p => key.StartsWith(p, StringComparison.OrdinalIgnoreCase));
                if (part != null && key.Length > part.Length) boxKeys.Add(key.Substring(part.Length).ToUpperInvariant());
            }

            foreach (string boxKey in boxKeys)
            {
                BoxFill fill = resolveBox(boxKey);

                // The signature area of a template often still holds sample text ("Nama ... (Contoh)").
                // Clear it first so it never prints around the signature or in an unused box
                // (request Hendra 2026-11-10).
                bool hasSign = markers.TryGetValue("SIGN_" + boxKey, out CellRange signRange);
                if (hasSign) sheet.ClearContents(ExpandToMergedArea(sheet, signRange));

                if (fill == null)
                {
                    // Nobody belongs to this box on this document (e.g. a step skipped because
                    // no one holds the position): mark the name line "-" so it reads as not applicable.
                    if (markers.TryGetValue("NAME_" + boxKey, out CellRange emptyNameRange))
                        WriteNameCellSafely(sheet, emptyNameRange.TopRowIndex, emptyNameRange.LeftColumnIndex, emptyNameRange.ColumnCount, "-");
                    continue;
                }

                if (markers.TryGetValue("NAME_" + boxKey, out CellRange nameRange))
                {
                    WriteNameCellSafely(sheet, nameRange.TopRowIndex, nameRange.LeftColumnIndex, nameRange.ColumnCount, fill.FullName);
                }

                if (markers.TryGetValue("TITLE_" + boxKey, out CellRange titleRange))
                {
                    SetValueBlackFontBottomAligned(ResolveMergeAnchor(sheet[titleRange.TopRowIndex, titleRange.LeftColumnIndex]), fill.PositionName);
                }

                if (hasSign
                    && !string.IsNullOrEmpty(fill.SignatureFullPath)
                    && File.Exists(fill.SignatureFullPath))
                {
                    AddPicture(sheet, fill.SignatureFullPath, signRange);
                }
            }

            UniformNameFontSize(workbook, sheet, markers
                .Where(m => m.Key.StartsWith("NAME_", StringComparison.OrdinalIgnoreCase))
                .Select(m => m.Value));
        }

        /// <summary>Smallest font size a name is printed at before it is split over two lines.</summary>
        const double NameMinFontSize = 8;
        /// <summary>Last resort for a name too long even for two lines at the minimum size.</summary>
        const double NameFloorFontSize = 6;

        /// <summary>
        /// Name boxes (Hendra 2026-11-26), in this order:
        ///   1. every name keeps the template's size when it fits;
        ///   2. otherwise all names on the sheet shrink to one common size, but not below 8 pt;
        ///   3. a name that still does not fit at that size is split over two lines at a space
        ///      (the row is made taller when the box has no room for the second line).
        /// Before this, one long name made every name on the sheet tiny (one common size, no floor).
        /// </summary>
        static void UniformNameFontSize(Workbook workbook, Worksheet sheet, IEnumerable<CellRange> nameRanges)
        {
            DevExpress.Office.DocumentUnit previousUnit = workbook.Unit;
            try
            {
                workbook.Unit = DevExpress.Office.DocumentUnit.Point;

                var cells = new List<(Cell Cell, CellRange Box, double Width, string Text, double Fit1, float TemplateSize, Font Font)>();
                using var bitmap = new Bitmap(1, 1);
                using Graphics graphics = Graphics.FromImage(bitmap);
                graphics.PageUnit = GraphicsUnit.Point;

                // width of a text at the template size, in points
                double Measure(string s, Font f) =>
                    graphics.MeasureString(s, f, int.MaxValue, StringFormat.GenericTypographic).Width;
                // the size at which a line of this width fits the box: a little room for the cell's
                // inner margin and the PDF renderer's own metrics
                static double FitSize(float templateSize, double boxWidth, double textWidth) =>
                    textWidth <= 0 ? templateSize : templateSize * (boxWidth - 4) * 0.95 / textWidth;

                try
                {
                    foreach (CellRange range in nameRanges)
                    {
                        CellRange box = ExpandToMergedArea(sheet, range);
                        double width = 0;
                        for (int c = box.LeftColumnIndex; c <= box.RightColumnIndex; c++)
                            if (sheet.Columns[c].Visible) width += sheet.Columns[c].Width;
                        Cell cell = sheet[box.TopRowIndex, box.LeftColumnIndex];
                        string text = cell.DisplayText;
                        if (string.IsNullOrEmpty(text) || width <= 0) continue;

                        float templateSize = (float)cell.Font.Size;
                        var font = new Font(string.IsNullOrEmpty(cell.Font.Name) ? "Arial" : cell.Font.Name, templateSize,
                            cell.Font.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
                        cells.Add((cell, box, width, text, FitSize(templateSize, width, Measure(text, font)), templateSize, font));
                    }
                    if (cells.Count == 0) return;

                    // 1 + 2: one common size, from the template's size down to the minimum
                    double common = cells.Max(x => (double)x.TemplateSize);
                    foreach (var x in cells) common = Math.Min(common, x.Fit1);
                    double minimum = Math.Min(NameMinFontSize, cells.Max(x => (double)x.TemplateSize));
                    common = Math.Max(minimum, Math.Floor(common * 2) / 2);   // half points

                    foreach (var x in cells)
                    {
                        x.Cell.Font.Size = common;
                        if (x.Fit1 >= common) continue;   // fits on one line

                        // 3: split at the space that gives the shortest longest line
                        string[] words = x.Text.Split(' ');
                        if (words.Length < 2)
                        {
                            // one long word: nothing to split, shrink it on its own
                            x.Cell.Font.Size = Math.Max(NameFloorFontSize, Math.Floor(x.Fit1 * 2) / 2);
                            continue;
                        }
                        string bestText = null;
                        double bestWidth = double.MaxValue;
                        for (int i = 1; i < words.Length; i++)
                        {
                            string first = string.Join(" ", words, 0, i);
                            string second = string.Join(" ", words, i, words.Length - i);
                            double w = Math.Max(Measure(first, x.Font), Measure(second, x.Font));
                            if (w < bestWidth) { bestWidth = w; bestText = first + "\n" + second; }
                        }
                        double fit2 = FitSize(x.TemplateSize, x.Width, bestWidth);
                        double size = fit2 >= common ? common : Math.Max(NameFloorFontSize, Math.Floor(fit2 * 2) / 2);

                        x.Cell.Value = bestText;
                        x.Cell.Font.Size = size;
                        x.Cell.Alignment.ShrinkToFit = false;
                        x.Cell.Alignment.WrapText = true;

                        // room for two lines: grow the box's last row when needed
                        double height = 0;
                        for (int r = x.Box.TopRowIndex; r <= x.Box.BottomRowIndex; r++)
                            if (sheet.Rows[r].Visible) height += sheet.Rows[r].Height;
                        double needed = size * 2 * 1.25 + 3;
                        if (height < needed)
                            sheet.Rows[x.Box.BottomRowIndex].Height += needed - height;
                    }
                }
                finally
                {
                    foreach (var x in cells) x.Font.Dispose();
                }
            }
            finally
            {
                workbook.Unit = previousUnit;
            }
        }

        /// <summary>The date format of every approval sheet (Hendra 2026-11-27).</summary>
        public const string DateFormat = "dd-mm-yyyy";
        const string DateFormatNet = "dd-MM-yyyy";
        /// <summary>Room the PDF renderer needs beside the text, in points (measured: 0.5-1.5).</summary>
        const double DateCellPadding = 2.5;
        /// <summary>A date is never printed smaller than this.</summary>
        const double DateFloorFontSize = 6;
        /// <summary>The width check warns when a date would be shrunk below this.</summary>
        const double DateReadableFontSize = 7;

        /// <summary>
        /// The font size at which <paramref name="text"/> fits <paramref name="width"/> points:
        /// the cell's own size when it fits, else smaller in half points.
        /// </summary>
        static double DateFitSize(Cell cell, string text, double width)
        {
            double size = cell.Font.Size > 0 ? cell.Font.Size : 10;
            using var bitmap = new Bitmap(1, 1);
            using Graphics graphics = Graphics.FromImage(bitmap);
            graphics.PageUnit = GraphicsUnit.Point;
            using var font = new Font(string.IsNullOrEmpty(cell.Font.Name) ? "Arial" : cell.Font.Name, (float)size,
                cell.Font.Bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
            double textWidth = graphics.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic).Width;
            if (textWidth <= 0 || textWidth + DateCellPadding <= width) return size;
            return Math.Floor(size * (width - DateCellPadding) / textWidth * 2) / 2;
        }

        static double VisibleWidth(Worksheet sheet, CellRange box)
        {
            double width = 0;
            for (int c = box.LeftColumnIndex; c <= box.RightColumnIndex; c++)
                if (sheet.Columns[c].Visible) width += sheet.Columns[c].Width;
            return width;
        }

        /// <summary>A date too wide for its cell gets a smaller font instead of printing #####.</summary>
        static void FitDateCell(Workbook workbook, Worksheet sheet, CellRange box, Cell cell, string text)
        {
            DevExpress.Office.DocumentUnit previousUnit = workbook.Unit;
            try
            {
                workbook.Unit = DevExpress.Office.DocumentUnit.Point;
                double width = VisibleWidth(sheet, box);
                if (width <= 0) return;
                double size = DateFitSize(cell, text, width);
                if (size < cell.Font.Size) cell.Font.Size = Math.Max(DateFloorFontSize, size);
            }
            catch
            {
                // the date is written anyway; only the size could not be fitted
            }
            finally
            {
                workbook.Unit = previousUnit;
            }
        }

        // Format angka Excel yang berisi token tanggal (d, y, atau mmm) di luar bagian
        // [..] (locale/warna) dan "teks literal".
        static bool IsDateNumberFormat(string numberFormat)
        {
            if (string.IsNullOrEmpty(numberFormat)) return false;
            string stripped = Regex.Replace(numberFormat.ToLowerInvariant(), "\\[[^\\]]*\\]|\"[^\"]*\"", "");
            return Regex.IsMatch(stripped, "[dy]|mmm");
        }

        /// <summary>Kotak POS&lt;id&gt; -> POSITION_ID, selain itu null.</summary>
        public static int? PositionIdOfBox(string boxKey) =>
            boxKey != null && boxKey.StartsWith("POS", StringComparison.OrdinalIgnoreCase) && int.TryParse(boxKey.Substring(3), out int id)
                ? id
                : (int?)null;

        // ===================================================================
        // Preview template dengan data contoh
        // ===================================================================

        /// <summary>
        /// Isi template dengan data & tanda tangan contoh lalu export ke PDF - dipakai
        /// tombol Preview di Document Category supaya admin bisa melihat hasil pengesahan
        /// sebelum template dipakai user.
        /// </summary>
        public static void RenderPreviewPdf(Workbook workbook, string outputPdfPath, Func<int, string> positionName)
        {
            var sample = new DocumentMaintenance
            {
                DOCUMENT_CODE = "HMMI/CONTOH/001",
                DOCUMENT_TRANSACTION_NAME = "Contoh Judul Dokumen",
                REVISION = 1,
                DOCUMENT_DATE = DateTime.Today,
                DOCUMENT_REVISION_0_DATE = DateTime.Today.AddYears(-1),
                DEPARTMENT_CODE = "DEPT",
                DEPARTMENT_NAME = "Contoh Department",
                SECTION_NAME = "Contoh Section",
            };

            // Kotak tanda tangan berisi tanda tangan elektronik (2026-11-06) - preview memakai contoh ketik.
            string signaturePath = SignatureService.RenderPng(SignatureService.MethodType, "Contoh TTD", SignatureService.TypeFonts[0]);

            BoxFill Resolve(string boxKey)
            {
                int? posId = PositionIdOfBox(boxKey);
                // Teks contoh sengaja pendek supaya muat di kotak sempit - nama asli
                // yang panjang tetap perlu dicek manual di template.
                string name = boxKey switch
                {
                    "DIBUAT" => "Nama Pembuat",
                    "DIPERIKSA" => "Nama Approver 1",
                    "DISETUJUI" => "Nama Approver 2",
                    "LAST" => "Nama Approver Akhir",
                    _ when boxKey.StartsWith("STEP") => "Nama Approver " + boxKey.Substring(4),
                    _ => "Nama Pejabat",
                };
                return new BoxFill
                {
                    FullName = name,
                    PositionName = posId != null ? (positionName(posId.Value) ?? "Jabatan") : "Jabatan",
                    SignatureFullPath = signaturePath,
                };
            }

            foreach (Worksheet sheet in workbook.Worksheets)
            {
                sheet.PrintOptions.FitToWidth = 1;
                sheet.PrintOptions.FitToHeight = 1;
                sheet.PrintOptions.FitToPage = true;
                Write(workbook, sheet, sample, Resolve);
            }

            workbook.Calculate();
            workbook.ExportToPdf(outputPdfPath);
        }

        // ===================================================================
        // Helper sel (dipakai juga oleh jalur ROW/COL lama di DocumentMaintenanceController)
        // ===================================================================

        public static void SetValueBlackFont(Cell cell, string value)
        {
            cell.SetValueFromText(CleanText(value));
            cell.Font.Color = Color.Black;
        }

        // Kalau sel target ternyata bagian NON-ANCHOR dari merged region, tulis ke anchor
        // (kiri-atas) merge itu - menulis ke sel non-anchor tidak dirender.
        /// <summary>
        /// A name defined on a merged box often refers only to its top-left cell (Excel does
        /// this when the merged cell is named from the Name Box). For a single-cell range
        /// inside a merged region, return the whole merged region so the signature fills the box.
        /// </summary>
        public static CellRange ExpandToMergedArea(Worksheet sheet, CellRange range)
        {
            if (range.RowCount != 1 || range.ColumnCount != 1) return range;
            IList<CellRange> merges = sheet[range.TopRowIndex, range.LeftColumnIndex].GetMergedRanges();
            return merges.Count > 0 ? merges[0] : range;
        }

        public static Cell ResolveMergeAnchor(Cell cell)
        {
            IList<CellRange> merges = cell.GetMergedRanges();
            if (merges.Count > 0)
            {
                CellRange anchor = merges[0];
                return cell.Worksheet[anchor.TopRowIndex, anchor.LeftColumnIndex];
            }
            return cell;
        }

        // Baris nama & jabatan dipaksa konsisten (center, bawah, non-bold) karena sering
        // menimpa teks contoh lama di template yang formatnya beda-beda.
        public static void SetValueBlackFontBottomAligned(Cell cell, string value)
        {
            SetValueBlackFont(cell, value);
            cell.Font.Bold = false;
            cell.Alignment.Horizontal = SpreadsheetHorizontalAlignment.Center;
            cell.Alignment.Vertical = SpreadsheetVerticalAlignment.Bottom;
        }

        /// <summary>
        /// Tulis nama ke sel - kalau sel itu bagian dari merged region (mis. area gambar
        /// tanda tangan + baris nama digabung jadi satu kotak), value dialihkan ke anchor
        /// merge itu. Kalau belum ada merge, buat baru selebar mergeCellCol.
        /// </summary>
        public static void WriteNameCellSafely(Worksheet sheet, int row, int col, int mergeCellCol, string value)
        {
            IList<CellRange> existingMerges = sheet[row, col].GetMergedRanges();
            Cell target;
            if (existingMerges.Count > 0)
            {
                CellRange existing = existingMerges[0];
                target = sheet[existing.TopRowIndex, existing.LeftColumnIndex];
                SetValueBlackFontBottomAligned(target, value);
            }
            else
            {
                target = sheet[row, col];
                SetValueBlackFontBottomAligned(target, value);
                sheet.MergeCells(sheet.Range.FromLTRB(col, row, col + mergeCellCol - 1, row));
            }

            // A name box is narrow (often ~16 characters at the template's 11pt); a longer name
            // was clipped on both sides. Shrink it to fit the box instead (Hendra 2026-11-25).
            target.Alignment.ShrinkToFit = true;
        }

        /// <summary>
        /// Tabs and non-breaking spaces become a single space, carriage returns are dropped and the
        /// ends are trimmed (line breaks inside the text are kept). A name stored with a trailing
        /// tab (user "dani", 2026-11-25) was not drawn at all in the PDF.
        /// </summary>
        public static string CleanText(string value) =>
            value == null ? null : Regex.Replace(value.Replace("\r", ""), @"[ \t ]+", " ").Trim();

        // Gambar dimuat di dalam kotak dengan rasio asli (tidak diregangkan) dan
        // diletakkan di tengah, sedikit lebih kecil dari kotak - tanda tangan elektronik
        // (2026-11-06) tidak boleh gepeng/melar mengikuti bentuk kotak.
        public static void AddPicture(Worksheet sheet, string imagePath, CellRange targetRange)
        {
            targetRange = ExpandToMergedArea(sheet, targetRange);
            Picture picture = sheet.Pictures.AddPicture(SpreadsheetImageSource.FromFile(imagePath), targetRange, true);

            float rangeWidth = 0, rangeHeight = 0;
            for (int c = targetRange.LeftColumnIndex; c <= targetRange.RightColumnIndex; c++)
                if (sheet.Columns[c].Visible) rangeWidth += (float)sheet.Columns[c].Width;
            for (int r = targetRange.TopRowIndex; r <= targetRange.BottomRowIndex; r++)
                if (sheet.Rows[r].Visible) rangeHeight += (float)sheet.Rows[r].Height;
            if (rangeWidth <= 0 || rangeHeight <= 0) return;

            float left = picture.Left, top = picture.Top;
            float scale = Math.Min(rangeWidth / picture.Width, rangeHeight / picture.Height) * 0.9f;
            float width = picture.Width * scale, height = picture.Height * scale;
            picture.LockAspectRatio = false;  // Width & Height diset eksplisit (rasio sudah dijaga lewat scale)
            picture.Width = width;
            picture.Height = height;
            picture.Left = left + (rangeWidth - picture.Width) / 2;
            picture.Top = top + (rangeHeight - picture.Height) / 2;
        }
    }
}
