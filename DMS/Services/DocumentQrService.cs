using DMS.Models;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;

namespace DMS.Services
{
    /// <summary>
    /// Document QR code (request Hendra 2026-11-27). Every PDF page of a document carries a QR with
    /// a link to /Verify/Doc holding the document number, its revision and, on a numbered
    /// controlled copy, the copy number. Scanned with a phone it opens the document's status (current
    /// or obsolete revision, copy in circulation or withdrawn); a USB scanner types the link into the
    /// search box, which recognises it (SearchController). Placed by Stamp Layout as stamp type QR.
    /// </summary>
    public static class DocumentQrService
    {
        public const string Path = "/Verify/Doc";

        /// <summary>
        /// 2026-11-30 (Hendra: not needed for now): false = no QR on document PDFs, no QR stamp in the
        /// Stamp Layout editors, no webcam scan button in the top bar. Saved QR positions and the
        /// /Verify/Doc page stay, so a QR printed earlier still opens. Set to true to bring it back.
        /// </summary>
        public const bool Enabled = false;

        /// <summary>Sample QR shown in the Stamp Layout editors (a real code, link to a sample number).</summary>
        public const string SampleImage = "/images/05_QR_SAMPLE.png";

        public static void EnsureSample(string webRootPath)
        {
            try
            {
                string path = webRootPath + SampleImage;
                if (!File.Exists(path)) File.WriteAllBytes(path, Png(Url("https://dcs", "SAMPLE/DOC-00/001", 0)));
            }
            catch (Exception) { /* the editors then show a broken image, documents are not affected */ }
        }

        /// <summary>
        /// The link in the QR. baseUrl = the server address (Signature Settings, else the request
        /// host). The number is escaped, so its slashes survive as one value.
        /// </summary>
        public static string Url(string baseUrl, string documentCode, int? revision, int? copyNo = null)
        {
            var sb = new StringBuilder((baseUrl ?? "").TrimEnd('/'));
            sb.Append(Path).Append("?no=").Append(Uri.EscapeDataString(documentCode ?? ""));
            if (revision != null) sb.Append("&rev=").Append(revision.Value);
            if (copyNo != null) sb.Append("&copy=").Append(copyNo.Value);
            return sb.ToString();
        }

        /// <summary>Server address for the QR: the one set in Signature Settings, else this request's.</summary>
        public static string BaseUrl(DBContext db, HttpRequest request)
        {
            string configured = SignatureService.VerifyBaseUrl(db);
            if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
            return request == null ? "" : request.Scheme + "://" + request.Host + request.PathBase;
        }

        /// <summary>PNG of a QR code (error correction M, quiet zone of two modules).</summary>
        public static byte[] Png(string text)
        {
            using var barCode = new DevExpress.BarCodes.BarCode();
            barCode.Symbology = DevExpress.BarCodes.Symbology.QRCode;
            // Byte mode reads CodeBinaryData (CodeText is ignored and throws when empty).
            barCode.Options.QRCode.CompactionMode = DevExpress.BarCodes.QRCodeCompactionMode.Byte;
            barCode.CodeBinaryData = Encoding.UTF8.GetBytes(text ?? "");
            barCode.Options.QRCode.ErrorLevel = DevExpress.BarCodes.QRCodeErrorLevel.M;
            barCode.Options.QRCode.ShowCodeText = false;
            barCode.Unit = GraphicsUnit.Pixel;
            barCode.Module = 8;
            barCode.Margins.Left = barCode.Margins.Right = barCode.Margins.Top = barCode.Margins.Bottom = 16;
            barCode.BackColor = Color.White;
            barCode.ForeColor = Color.Black;
            using var stream = new MemoryStream();
            barCode.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }

        /// <summary>QR image for PdfSharp; dispose it after drawing.</summary>
        public static XImage Image(string text)
        {
            byte[] png = Png(text);
            // PdfSharp reads the stream's buffer directly: it must be publicly visible
            return XImage.FromStream(new MemoryStream(png, 0, png.Length, false, true));
        }

        /// <summary>Draws the QR where the layout puts it on one page.</summary>
        public static void Draw(XGraphics gfx, StampLayoutService.Layout layout, PdfPage page, int pageNo, XImage qr) =>
            layout.Draw(gfx, StampLayoutService.Qr, page.Width.Point, page.Height.Point, qr, pageNo);

        /// <summary>Puts the QR of this link on every page of a PDF file (rewrites the file).</summary>
        public static void Stamp(string pdfPath, StampLayoutService.Layout layout, string url)
        {
            if (string.IsNullOrEmpty(url) || layout == null) return;
            using PdfDocument document = PdfReader.Open(pdfPath, PdfDocumentOpenMode.Modify);
            document.Version = 17;
            using XImage qr = Image(url);
            int pageNo = 0;
            foreach (PdfPage page in document.Pages)
            {
                using XGraphics gfx = XGraphics.FromPdfPage(page);
                Draw(gfx, layout, page, ++pageNo, qr);
            }
            document.Save(pdfPath);
        }
    }
}
