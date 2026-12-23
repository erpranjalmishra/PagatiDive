using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace PagatiDive {

internal sealed class OcrHit {
    internal string Text;
    internal Rectangle Bounds;

    internal OcrHit() {
        Text = "";
        Bounds = Rectangle.Empty;
    }

    internal OcrHit(string text, Rectangle bounds) {
        Text = text ?? "";
        Bounds = bounds;
    }
}

internal static class DocsOcr {
    const int MaxZipEntryBytes = 4 * 1024 * 1024;
    const int MaxZipTotalBytes = 10 * 1024 * 1024;
    const int MaxXmlChars = 4 * 1024 * 1024;
    const int MaxXlsxSheets = 5;
    const int MaxXlsxRowsPerSheet = 300;
    const int MaxXlsxColGap = 64;
    const int MaxPdfFileBytes = 24 * 1024 * 1024;
    const int MaxPdfStreams = 200;
    const int MaxPdfDecodedStreamBytes = 64 * 1024;
    const int MaxPdfOcrPages = 3;
    const int MinPdfTextChars = 40;
    const int MinPdfAlphaNumChars = 12;
    const int DefaultOcrTimeoutMs = 15000;
    const int PdfOcrTimeoutMs = 25000;
    const int MaxImageFileBytes = 24 * 1024 * 1024;
    const int MaxTiffOcrFrames = 3;
    const int MaxDiffSamplesX = 96;
    const int MaxDiffSamplesY = 64;
    const int PixelDiffThreshold = 18;

    static readonly string[] SupportedExtensions = new string[] {
        ".pdf", ".docx", ".xlsx", ".pptx", ".odt",
        ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".webp", ".gif"
    };

    static readonly string[] ImageExtensions = new string[] {
        ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".webp", ".gif"
    };

    static readonly Regex SlideNumberRegex = new Regex(@"slide(\d+)\.xml$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex SheetNumberRegex = new Regex(@"sheet(\d+)\.xml$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex HeaderFooterNumberRegex = new Regex(@"(header|footer)(\d*)\.xml$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex PdfLengthRegex = new Regex(@"/Length\s+(\d+)\b(?!\s+\d+\s+R)", RegexOptions.Compiled);
    static readonly Regex PdfFilterRegex = new Regex(@"/Filter\b", RegexOptions.Compiled);
    static readonly Regex PdfFlateRegex = new Regex(@"/(FlateDecode|Fl)\b", RegexOptions.Compiled);
    static readonly Regex PdfFilterArrayRegex = new Regex(@"/Filter\s*\[([^\]]*)\]", RegexOptions.Compiled);
    static readonly Regex PdfSkipDictRegex = new Regex(@"(/Subtype\s*/Image\b|/Type\s*/(Metadata|XRef|ObjStm)\b)", RegexOptions.Compiled);

    static readonly Encoding PdfTextEncoding = GetPdfEncoding();

    static Encoding GetPdfEncoding() {
        try { return Encoding.GetEncoding(1252); } catch (Exception) { }
        try { return Encoding.GetEncoding(28591); } catch (Exception) { }
        return Encoding.UTF8;
    }

    internal static bool SupportsFile(string path) {
        if (String.IsNullOrWhiteSpace(path)) return false;
        string ext = GetExt(path);
        return ContainsIgnoreCase(SupportedExtensions, ext);
    }

    internal static string ReadRichFile(string path, int maxChars = 16000) {
        if (maxChars <= 0) return "";
        if (String.IsNullOrWhiteSpace(path) || !File.Exists(path)) return "";
        string ext = GetExt(path);
        string text = "";
        if (ext == ".docx") {
            text = ReadDocx(path, maxChars);
        } else if (ext == ".xlsx") {
            text = ReadXlsx(path, maxChars);
        } else if (ext == ".pptx") {
            text = ReadPptx(path, maxChars);
        } else if (ext == ".odt") {
            text = ReadOdt(path, maxChars);
        } else if (ext == ".pdf") {
            text = ReadPdf(path, maxChars);
        } else if (ContainsIgnoreCase(ImageExtensions, ext)) {
            text = OcrImageFile(path, maxChars);
        } else {
            return "";
        }
        return CapText(CleanExtractedText(text), maxChars);
    }

    internal static List<OcrHit> RecognizeBitmap(Bitmap bmp) {
        var result = new List<OcrHit>();
        if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0) return result;
        int width = bmp.Width;
        int height = bmp.Height;
        byte[] png = EncodeBitmapPng(bmp);
        if (png == null || png.Length == 0) return result;

        var lines = RunWithTimeout<List<OcrLineData>>(
            delegate { return OcrImageBytesCore(png, width, height, true, false); },
            DefaultOcrTimeoutMs,
            null);
        if (lines == null) return result;

        for (int i = 0; i < lines.Count; i++) {
            OcrLineData line = lines[i];
            if (!String.IsNullOrWhiteSpace(line.Text) && !line.Bounds.IsEmpty) {
                result.Add(new OcrHit(line.Text, line.Bounds));
            }
            for (int w = 0; w < line.Words.Count; w++) {
                OcrHit wh = line.Words[w];
                if (!String.IsNullOrWhiteSpace(wh.Text) && !wh.Bounds.IsEmpty) {
                    result.Add(wh);
                }
            }
        }
        return result;
    }

    internal static Rectangle FindTextOnBitmap(Bitmap bmp, string query, Rectangle? nearHint = null) {
        if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0) return Rectangle.Empty;
        string normQuery = NormalizeForMatch(query);
        if (normQuery.Length == 0) return Rectangle.Empty;
        string[] queryTokens = SplitTokens(normQuery);
        if (queryTokens.Length == 0) return Rectangle.Empty;

        int width = bmp.Width;
        int height = bmp.Height;
        byte[] png = EncodeBitmapPng(bmp);
        if (png == null || png.Length == 0) return Rectangle.Empty;

        var lines = RunWithTimeout<List<OcrLineData>>(
            delegate { return OcrImageBytesCore(png, width, height, true, false); },
            DefaultOcrTimeoutMs,
            null);
        if (lines == null || lines.Count == 0) return Rectangle.Empty;

        return FindBestMatch(lines, normQuery, queryTokens, nearHint);
    }

    internal static string OcrBitmapText(Bitmap bmp, int maxChars = 12000) {
        if (maxChars <= 0 || bmp == null || bmp.Width <= 0 || bmp.Height <= 0) return "";
        int width = bmp.Width;
        int height = bmp.Height;
        byte[] png = EncodeBitmapPng(bmp);
        if (png == null || png.Length == 0) return "";

        var lines = RunWithTimeout<List<OcrLineData>>(
            delegate { return OcrImageBytesCore(png, width, height, false, false); },
            DefaultOcrTimeoutMs,
            null);
        if (lines == null || lines.Count == 0) return "";

        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i++) {
            string lineText = lines[i].Text;
            if (String.IsNullOrWhiteSpace(lineText)) continue;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(lineText.Trim());
            if (sb.Length >= maxChars + 64) break;
        }
        return CapText(sb.ToString(), maxChars);
    }

    internal static double FrameDiffRatio(Bitmap before, Bitmap after) {
        if (before == null && after == null) return 0.0;
        if (before == null || after == null) return 1.0;
        if (Object.ReferenceEquals(before, after)) return 0.0;
        int width = before.Width;
        int height = before.Height;
        if (width != after.Width || height != after.Height) return 1.0;
        if (width <= 0 || height <= 0) return 0.0;

        PixelFormat fmt = PixelFormat.Format32bppArgb;
        int bpp = 4;
        if (before.PixelFormat == after.PixelFormat) {
            if (before.PixelFormat == PixelFormat.Format24bppRgb) {
                fmt = PixelFormat.Format24bppRgb;
                bpp = 3;
            } else if (before.PixelFormat == PixelFormat.Format32bppRgb || before.PixelFormat == PixelFormat.Format32bppArgb) {
                fmt = before.PixelFormat;
                bpp = 4;
            }
        }

        var rect = new Rectangle(0, 0, width, height);
        BitmapData bd1 = null;
        BitmapData bd2 = null;
        try {
            bd1 = before.LockBits(rect, ImageLockMode.ReadOnly, fmt);
            bd2 = after.LockBits(rect, ImageLockMode.ReadOnly, fmt);
            int rowBytes = width * bpp;
            int stepX = Math.Max(1, width / MaxDiffSamplesX);
            int stepY = Math.Max(1, height / MaxDiffSamplesY);
            byte[] row1 = new byte[rowBytes];
            byte[] row2 = new byte[rowBytes];
            int stride1 = bd1.Stride;
            int stride2 = bd2.Stride;
            IntPtr scan1 = bd1.Scan0;
            IntPtr scan2 = bd2.Scan0;
            int sampled = 0;
            int changed = 0;

            for (int y = 0; y < height; y += stepY) {
                Marshal.Copy(IntPtr.Add(scan1, y * stride1), row1, 0, rowBytes);
                Marshal.Copy(IntPtr.Add(scan2, y * stride2), row2, 0, rowBytes);
                for (int x = 0; x < width; x += stepX) {
                    int idx = x * bpp;
                    int db = row1[idx] - row2[idx];
                    if (db < 0) db = -db;
                    int dg = row1[idx + 1] - row2[idx + 1];
                    if (dg < 0) dg = -dg;
                    int dr = row1[idx + 2] - row2[idx + 2];
                    if (dr < 0) dr = -dr;
                    sampled++;
                    if (dr + dg + db > PixelDiffThreshold) changed++;
                }
            }
            if (sampled <= 0) return 0.0;
            double ratio = (double)changed / (double)sampled;
            if (ratio < 0.0) return 0.0;
            if (ratio > 1.0) return 1.0;
            return ratio;
        } finally {
            if (bd2 != null) {
                try { after.UnlockBits(bd2); } catch (Exception) { }
            }
            if (bd1 != null) {
                try { before.UnlockBits(bd1); } catch (Exception) { }
            }
        }
    }

    static string GetExt(string path) {
        try { return (Path.GetExtension(path) ?? "").ToLowerInvariant(); } catch (Exception) { return ""; }
    }

    static bool ContainsIgnoreCase(string[] items, string value) {
        if (String.IsNullOrEmpty(value)) return false;
        for (int i = 0; i < items.Length; i++) {
            if (String.Equals(items[i], value, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static string CapText(string s, int maxChars) {
        if (String.IsNullOrEmpty(s)) return "";
        if (s.Length <= maxChars) return s;
        int cut = maxChars;
        int minBreak = Math.Max(0, maxChars * 3 / 4);
        int br = s.LastIndexOfAny(new char[] { '\n', ' ', '\t' }, Math.Min(maxChars, s.Length - 1));
        if (br >= minBreak) cut = br;
        return s.Substring(0, cut).TrimEnd();
    }

    static string CleanExtractedText(string raw) {
        if (String.IsNullOrEmpty(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        bool prevWasCR = false;
        int blankRun = 0;
        for (int i = 0; i < raw.Length; i++) {
            char c = raw[i];
            if (c == '\r') {
                sb.Append('\n');
                prevWasCR = true;
                blankRun++;
                continue;
            }
            if (c == '\n') {
                if (prevWasCR) {
                    prevWasCR = false;
                    continue;
                }
                sb.Append('\n');
                blankRun++;
                continue;
            }
            prevWasCR = false;
            if (c == '\t') {
                sb.Append('\t');
                blankRun = 0;
                continue;
            }
            if (c < ' ' || c == '\u007F') {
                continue;
            }
            if (blankRun > 2) {
                while (sb.Length >= 3 && sb[sb.Length - 1] == '\n' && sb[sb.Length - 2] == '\n' && sb[sb.Length - 3] == '\n') {
                    sb.Length--;
                }
            }
            blankRun = 0;
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    static int CountAlphaNum(string s) {
        if (String.IsNullOrEmpty(s)) return 0;
        int count = 0;
        for (int i = 0; i < s.Length; i++) {
            if (Char.IsLetterOrDigit(s[i])) count++;
        }
        return count;
    }

    // ==================== Zip & XML Safety Helpers ====================

    static ZipArchive OpenZipRead(string path, out FileStream fs) {
        fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try {
            return new ZipArchive(fs, ZipArchiveMode.Read, false);
        } catch (Exception) {
            fs.Dispose();
            fs = null;
            throw;
        }
    }

    static byte[] ReadZipEntryBytes(ZipArchiveEntry entry, ref long totalRead) {
        if (entry == null) return new byte[0];
        if (entry.Length > MaxZipEntryBytes) {
            throw new InvalidDataException("Archive XML entry exceeds 4 MB safety limit: " + entry.FullName);
        }
        using (Stream s = entry.Open())
        using (var ms = new MemoryStream()) {
            byte[] buf = new byte[16384];
            long entryRead = 0;
            while (true) {
                int n = s.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                entryRead += n;
                totalRead += n;
                if (entryRead > MaxZipEntryBytes) {
                    throw new InvalidDataException("Archive XML entry exceeds 4 MB safety limit: " + entry.FullName);
                }
                if (totalRead > MaxZipTotalBytes) {
                    throw new InvalidDataException("Archive uncompressed XML content exceeds 10 MB safety limit.");
                }
                ms.Write(buf, 0, n);
            }
            return ms.ToArray();
        }
    }

    static XmlReader CreateSafeXmlReader(byte[] xmlBytes) {
        var settings = new XmlReaderSettings();
        settings.DtdProcessing = DtdProcessing.Prohibit;
        settings.XmlResolver = null;
        settings.IgnoreComments = true;
        settings.IgnoreProcessingInstructions = true;
        settings.MaxCharactersFromEntities = 1024;
        settings.MaxCharactersInDocument = MaxXmlChars;
        var ms = new MemoryStream(xmlBytes, false);
        try {
            return XmlReader.Create(ms, settings);
        } catch (Exception) {
            ms.Dispose();
            throw;
        }
    }

    static ZipArchiveEntry FindEntryIgnoreCase(ZipArchive zip, string entryPath) {
        if (String.IsNullOrEmpty(entryPath)) return null;
        string normalized = entryPath.Replace('\\', '/').TrimStart('/');
        for (int i = 0; i < zip.Entries.Count; i++) {
            ZipArchiveEntry e = zip.Entries[i];
            if (String.Equals(e.FullName.Replace('\\', '/').TrimStart('/'), normalized, StringComparison.OrdinalIgnoreCase)) {
                return e;
            }
        }
        return null;
    }

    static int ExtractTrailingNumber(string name, Regex rx) {
        Match m = rx.Match(name ?? "");
        if (!m.Success) return Int32.MaxValue;
        string digits = m.Groups[m.Groups.Count - 1].Value;
        int num;
        if (Int32.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out num)) return num;
        return 0;
    }

    // ==================== DOCX ====================

    static string ReadDocx(string path, int maxChars) {
        FileStream fs = null;
        try {
            using (ZipArchive zip = OpenZipRead(path, out fs)) {
                long totalRead = 0;
                int limit = maxChars + 128;
                var body = new StringBuilder();
                ZipArchiveEntry docEntry = FindEntryIgnoreCase(zip, "word/document.xml");
                if (docEntry != null) {
                    byte[] docBytes = ReadZipEntryBytes(docEntry, ref totalRead);
                    ReadWordXml(docBytes, body, limit);
                }

                // Include headers and footers when the main document is short.
                if (body.Length < 2500) {
                    var headers = new List<ZipArchiveEntry>();
                    var footers = new List<ZipArchiveEntry>();
                    for (int i = 0; i < zip.Entries.Count; i++) {
                        ZipArchiveEntry e = zip.Entries[i];
                        string n = e.FullName.Replace('\\', '/');
                        if (n.StartsWith("word/header", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) {
                            headers.Add(e);
                        } else if (n.StartsWith("word/footer", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) {
                            footers.Add(e);
                        }
                    }
                    Comparison<ZipArchiveEntry> cmp = delegate(ZipArchiveEntry a, ZipArchiveEntry b) {
                        int na = ExtractTrailingNumber(a.FullName, HeaderFooterNumberRegex);
                        int nb = ExtractTrailingNumber(b.FullName, HeaderFooterNumberRegex);
                        if (na != nb) return na.CompareTo(nb);
                        return StringComparer.OrdinalIgnoreCase.Compare(a.FullName, b.FullName);
                    };
                    headers.Sort(cmp);
                    footers.Sort(cmp);

                    var headerText = new StringBuilder();
                    for (int i = 0; i < headers.Count && headerText.Length < 1000; i++) {
                        byte[] hb = ReadZipEntryBytes(headers[i], ref totalRead);
                        ReadWordXml(hb, headerText, 1000);
                    }
                    var footerText = new StringBuilder();
                    for (int i = 0; i < footers.Count && footerText.Length < 1000; i++) {
                        byte[] fb = ReadZipEntryBytes(footers[i], ref totalRead);
                        ReadWordXml(fb, footerText, 1000);
                    }

                    var combined = new StringBuilder();
                    string ht = headerText.ToString().Trim();
                    string bt = body.ToString().Trim();
                    string ft = footerText.ToString().Trim();
                    if (ht.Length > 0) {
                        combined.Append(ht);
                        combined.Append('\n');
                    }
                    if (bt.Length > 0) {
                        combined.Append(bt);
                    }
                    if (ft.Length > 0) {
                        if (combined.Length > 0) combined.Append('\n');
                        combined.Append(ft);
                    }
                    return combined.ToString();
                }

                return body.ToString();
            }
        } finally {
            if (fs != null) fs.Dispose();
        }
    }

    static void ReadWordXml(byte[] xmlBytes, StringBuilder sb, int maxLen) {
        if (xmlBytes == null || xmlBytes.Length == 0) return;
        using (XmlReader xr = CreateSafeXmlReader(xmlBytes)) {
            int skipDepth = 0;
            int cellDepth = 0;
            int rowDepth = 0;
            bool inText = false;
            int rowCellsWritten = 0;
            int cellParagraphsWritten = 0;
            bool paraHasText = false;
            var cellBuf = new StringBuilder();

            while (xr.Read() && sb.Length < maxLen) {
                XmlNodeType nt = xr.NodeType;
                if (nt == XmlNodeType.Element) {
                    string local = xr.LocalName;
                    bool empty = xr.IsEmptyElement;
                    if (skipDepth > 0) {
                        if (!empty) skipDepth++;
                        continue;
                    }
                    if (local == "del" || local == "delText" || local == "instrText") {
                        // Ignore tracked deletions and field instruction text.
                        if (!empty) skipDepth = 1;
                        continue;
                    }
                    if (local == "tr") {
                        rowDepth++;
                        rowCellsWritten = 0;
                    } else if (local == "tc") {
                        cellDepth++;
                        cellParagraphsWritten = 0;
                        cellBuf.Length = 0;
                    } else if (local == "p") {
                        paraHasText = false;
                        if (cellDepth > 0 && cellParagraphsWritten > 0) {
                            cellBuf.Append(' ');
                        }
                    } else if (local == "t") {
                        if (!empty) inText = true;
                    } else if (local == "tab") {
                        if (cellDepth > 0) cellBuf.Append(' ');
                        else sb.Append('\t');
                        paraHasText = true;
                    } else if (local == "br" || local == "cr") {
                        if (cellDepth > 0) cellBuf.Append(' ');
                        else sb.Append('\n');
                        paraHasText = true;
                    }
                } else if (nt == XmlNodeType.Text || nt == XmlNodeType.SignificantWhitespace || nt == XmlNodeType.Whitespace) {
                    if (skipDepth == 0 && inText) {
                        string v = xr.Value;
                        if (!String.IsNullOrEmpty(v)) {
                            if (cellDepth > 0) cellBuf.Append(v);
                            else sb.Append(v);
                            paraHasText = true;
                        }
                    }
                } else if (nt == XmlNodeType.EndElement) {
                    string local = xr.LocalName;
                    if (skipDepth > 0) {
                        skipDepth--;
                        continue;
                    }
                    if (local == "t") {
                        inText = false;
                    } else if (local == "p") {
                        if (cellDepth > 0) {
                            if (paraHasText) cellParagraphsWritten++;
                        } else if (paraHasText || (sb.Length > 0 && sb[sb.Length - 1] != '\n')) {
                            sb.Append('\n');
                        }
                    } else if (local == "tc") {
                        if (cellDepth > 0) cellDepth--;
                        if (cellDepth == 0) {
                            if (rowCellsWritten > 0) sb.Append(" | ");
                            sb.Append(Regex.Replace(cellBuf.ToString().Trim(), @"\s+", " "));
                            cellBuf.Length = 0;
                            rowCellsWritten++;
                        }
                    } else if (local == "tr") {
                        if (rowDepth > 0) rowDepth--;
                        if (rowDepth == 0 && rowCellsWritten > 0) {
                            sb.Append('\n');
                            rowCellsWritten = 0;
                        }
                    }
                }
            }
        }
    }

    // ==================== XLSX ====================

    sealed class SheetRef {
        internal string Name;
        internal string TargetPath;
    }

    static string ReadXlsx(string path, int maxChars) {
        FileStream fs = null;
        try {
            using (ZipArchive zip = OpenZipRead(path, out fs)) {
                long totalRead = 0;
                int limit = maxChars + 128;
                List<string> sharedStrings = ReadSharedStrings(zip, ref totalRead);
                List<SheetRef> sheets = ReadWorkbookSheets(zip, ref totalRead);
                if (sheets.Count > MaxXlsxSheets) {
                    sheets.RemoveRange(MaxXlsxSheets, sheets.Count - MaxXlsxSheets);
                }

                var sb = new StringBuilder();
                for (int i = 0; i < sheets.Count && sb.Length < limit; i++) {
                    SheetRef sr = sheets[i];
                    ZipArchiveEntry se = FindEntryIgnoreCase(zip, sr.TargetPath);
                    if (se == null) continue;
                    byte[] sheetBytes = ReadZipEntryBytes(se, ref totalRead);
                    var sheetBody = new StringBuilder();
                    ReadWorksheet(sheetBytes, sharedStrings, sheetBody, limit - sb.Length);
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append("=== Sheet: ");
                    sb.Append(String.IsNullOrWhiteSpace(sr.Name) ? ("Sheet " + (i + 1).ToString(CultureInfo.InvariantCulture)) : sr.Name.Trim());
                    sb.Append(" ===\n");
                    sb.Append(sheetBody.ToString());
                }
                return sb.ToString();
            }
        } finally {
            if (fs != null) fs.Dispose();
        }
    }

    static List<string> ReadSharedStrings(ZipArchive zip, ref long totalRead) {
        var list = new List<string>();
        ZipArchiveEntry entry = FindEntryIgnoreCase(zip, "xl/sharedStrings.xml");
        if (entry == null) return list;
        byte[] bytes = ReadZipEntryBytes(entry, ref totalRead);
        using (XmlReader xr = CreateSafeXmlReader(bytes)) {
            bool inSi = false;
            bool inText = false;
            int phoneticDepth = 0;
            var cur = new StringBuilder();
            while (xr.Read()) {
                if (xr.NodeType == XmlNodeType.Element) {
                    string local = xr.LocalName;
                    bool empty = xr.IsEmptyElement;
                    if (phoneticDepth > 0) {
                        if (!empty) phoneticDepth++;
                        continue;
                    }
                    if (local == "rPh") {
                        if (!empty) phoneticDepth = 1;
                        continue;
                    }
                    if (local == "si") {
                        inSi = true;
                        cur.Length = 0;
                        if (empty) {
                            list.Add("");
                            inSi = false;
                        }
                    } else if (inSi && local == "t" && !empty) {
                        inText = true;
                    }
                } else if (xr.NodeType == XmlNodeType.Text || xr.NodeType == XmlNodeType.SignificantWhitespace || xr.NodeType == XmlNodeType.Whitespace) {
                    if (inSi && inText && phoneticDepth == 0) {
                        cur.Append(xr.Value);
                    }
                } else if (xr.NodeType == XmlNodeType.EndElement) {
                    string local = xr.LocalName;
                    if (phoneticDepth > 0) {
                        phoneticDepth--;
                        continue;
                    }
                    if (local == "t") {
                        inText = false;
                    } else if (local == "si") {
                        list.Add(cur.ToString());
                        cur.Length = 0;
                        inSi = false;
                    }
                }
            }
        }
        return list;
    }

    static List<SheetRef> ReadWorkbookSheets(ZipArchive zip, ref long totalRead) {
        var rels = new Dictionary<string, string>(StringComparer.Ordinal);
        ZipArchiveEntry relsEntry = FindEntryIgnoreCase(zip, "xl/_rels/workbook.xml.rels");
        if (relsEntry != null) {
            byte[] relBytes = ReadZipEntryBytes(relsEntry, ref totalRead);
            using (XmlReader xr = CreateSafeXmlReader(relBytes)) {
                while (xr.Read()) {
                    if (xr.NodeType == XmlNodeType.Element && xr.LocalName == "Relationship") {
                        string id = xr.GetAttribute("Id");
                        string target = xr.GetAttribute("Target");
                        if (!String.IsNullOrEmpty(id) && !String.IsNullOrEmpty(target)) {
                            string clean = target.Replace('\\', '/');
                            if (clean.StartsWith("/", StringComparison.Ordinal)) {
                                clean = clean.TrimStart('/');
                            } else if (!clean.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)) {
                                clean = "xl/" + clean;
                            }
                            rels[id] = clean;
                        }
                    }
                }
            }
        }

        var sheets = new List<SheetRef>();
        ZipArchiveEntry wbEntry = FindEntryIgnoreCase(zip, "xl/workbook.xml");
        if (wbEntry != null) {
            byte[] wbBytes = ReadZipEntryBytes(wbEntry, ref totalRead);
            using (XmlReader xr = CreateSafeXmlReader(wbBytes)) {
                int sheetIdx = 0;
                while (xr.Read()) {
                    if (xr.NodeType == XmlNodeType.Element && xr.LocalName == "sheet") {
                        sheetIdx++;
                        string name = xr.GetAttribute("name") ?? ("Sheet" + sheetIdx.ToString(CultureInfo.InvariantCulture));
                        string rid = xr.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
                        if (String.IsNullOrEmpty(rid)) {
                            rid = xr.GetAttribute("r:id");
                        }
                        string target = null;
                        if (!String.IsNullOrEmpty(rid) && rels.ContainsKey(rid)) {
                            target = rels[rid];
                        } else {
                            target = "xl/worksheets/sheet" + sheetIdx.ToString(CultureInfo.InvariantCulture) + ".xml";
                        }
                        var sr = new SheetRef();
                        sr.Name = name;
                        sr.TargetPath = target;
                        sheets.Add(sr);
                    }
                }
            }
        }

        if (sheets.Count == 0) {
            var fallback = new List<ZipArchiveEntry>();
            for (int i = 0; i < zip.Entries.Count; i++) {
                ZipArchiveEntry e = zip.Entries[i];
                string n = e.FullName.Replace('\\', '/');
                if (n.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) {
                    fallback.Add(e);
                }
            }
            fallback.Sort(delegate(ZipArchiveEntry a, ZipArchiveEntry b) {
                int na = ExtractTrailingNumber(a.FullName, SheetNumberRegex);
                int nb = ExtractTrailingNumber(b.FullName, SheetNumberRegex);
                if (na != nb) return na.CompareTo(nb);
                return StringComparer.OrdinalIgnoreCase.Compare(a.FullName, b.FullName);
            });
            for (int i = 0; i < fallback.Count; i++) {
                var sr = new SheetRef();
                sr.Name = Path.GetFileNameWithoutExtension(fallback[i].FullName);
                sr.TargetPath = fallback[i].FullName;
                sheets.Add(sr);
            }
        }
        return sheets;
    }

    static void ReadWorksheet(byte[] sheetBytes, List<string> sharedStrings, StringBuilder sb, int maxLen) {
        if (sheetBytes == null || sheetBytes.Length == 0 || maxLen <= 0) return;
        using (XmlReader xr = CreateSafeXmlReader(sheetBytes)) {
            int rowsRead = 0;
            bool inRow = false;
            bool inCell = false;
            bool inValue = false;
            bool inInlineText = false;
            string cellType = "";
            int cellCol = -1;
            int nextCol = 0;
            var cellBuf = new StringBuilder();
            var rowCells = new List<string>();
            bool rowHasContent = false;

            while (xr.Read() && sb.Length < maxLen) {
                XmlNodeType nt = xr.NodeType;
                if (nt == XmlNodeType.Element) {
                    string local = xr.LocalName;
                    bool empty = xr.IsEmptyElement;
                    if (local == "row") {
                        if (rowsRead >= MaxXlsxRowsPerSheet) break;
                        inRow = true;
                        rowCells.Clear();
                        nextCol = 0;
                        rowHasContent = false;
                        if (empty) {
                            inRow = false;
                            rowsRead++;
                        }
                    } else if (inRow && local == "c") {
                        inCell = true;
                        cellType = xr.GetAttribute("t") ?? "";
                        string refAttr = xr.GetAttribute("r");
                        cellCol = ColRefToIndex(refAttr);
                        if (cellCol < 0) cellCol = nextCol;
                        cellBuf.Length = 0;
                        if (empty) {
                            inCell = false;
                            nextCol = Math.Max(nextCol, cellCol + 1);
                        }
                    } else if (inCell && local == "v" && !empty) {
                        inValue = true;
                    } else if (inCell && local == "t" && cellType == "inlineStr" && !empty) {
                        inInlineText = true;
                    }
                } else if (nt == XmlNodeType.Text || nt == XmlNodeType.SignificantWhitespace || nt == XmlNodeType.Whitespace) {
                    if (inCell && (inValue || inInlineText)) {
                        cellBuf.Append(xr.Value);
                    }
                } else if (nt == XmlNodeType.EndElement) {
                    string local = xr.LocalName;
                    if (local == "v") {
                        inValue = false;
                    } else if (local == "t") {
                        inInlineText = false;
                    } else if (local == "c" && inCell) {
                        inCell = false;
                        string rawVal = cellBuf.ToString();
                        string val = rawVal;
                        if (cellType == "s") {
                            int idx;
                            if (Int32.TryParse(rawVal.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out idx) && idx >= 0 && idx < sharedStrings.Count) {
                                val = sharedStrings[idx];
                            }
                        } else if (cellType == "b") {
                            val = rawVal.Trim() == "1" ? "TRUE" : "FALSE";
                        }
                        val = val.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
                        if (cellCol >= 0) {
                            int gap = cellCol - rowCells.Count;
                            if (gap > MaxXlsxColGap) {
                                cellCol = rowCells.Count + MaxXlsxColGap;
                            }
                            while (rowCells.Count < cellCol) rowCells.Add("");
                            if (cellCol == rowCells.Count) rowCells.Add(val);
                            else rowCells[cellCol] = val;
                            nextCol = cellCol + 1;
                        }
                        if (val.Length > 0) rowHasContent = true;
                    } else if (local == "row" && inRow) {
                        inRow = false;
                        rowsRead++;
                        if (rowHasContent) {
                            while (rowCells.Count > 0 && rowCells[rowCells.Count - 1].Length == 0) {
                                rowCells.RemoveAt(rowCells.Count - 1);
                            }
                            if (rowCells.Count > 0) {
                                for (int c = 0; c < rowCells.Count; c++) {
                                    if (c > 0) sb.Append('\t');
                                    sb.Append(rowCells[c]);
                                }
                                sb.Append('\n');
                            }
                        }
                    }
                }
            }
        }
    }

    static int ColRefToIndex(string cellRef) {
        if (String.IsNullOrEmpty(cellRef)) return -1;
        int col = 0;
        bool sawLetter = false;
        for (int i = 0; i < cellRef.Length; i++) {
            char c = cellRef[i];
            if (c >= 'A' && c <= 'Z') {
                col = col * 26 + (c - 'A' + 1);
                sawLetter = true;
            } else if (c >= 'a' && c <= 'z') {
                col = col * 26 + (c - 'a' + 1);
                sawLetter = true;
            } else {
                break;
            }
        }
        return sawLetter ? (col - 1) : -1;
    }

    // ==================== PPTX ====================

    static string ReadPptx(string path, int maxChars) {
        FileStream fs = null;
        try {
            using (ZipArchive zip = OpenZipRead(path, out fs)) {
                long totalRead = 0;
                int limit = maxChars + 128;
                var slides = new List<ZipArchiveEntry>();
                for (int i = 0; i < zip.Entries.Count; i++) {
                    ZipArchiveEntry e = zip.Entries[i];
                    string n = e.FullName.Replace('\\', '/');
                    if (n.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) {
                        slides.Add(e);
                    }
                }
                slides.Sort(delegate(ZipArchiveEntry a, ZipArchiveEntry b) {
                    int na = ExtractTrailingNumber(a.FullName, SlideNumberRegex);
                    int nb = ExtractTrailingNumber(b.FullName, SlideNumberRegex);
                    if (na != nb) return na.CompareTo(nb);
                    return StringComparer.OrdinalIgnoreCase.Compare(a.FullName, b.FullName);
                });

                var sb = new StringBuilder();
                for (int i = 0; i < slides.Count && sb.Length < limit; i++) {
                    int slideNum = ExtractTrailingNumber(slides[i].FullName, SlideNumberRegex);
                    if (slideNum == Int32.MaxValue) slideNum = i + 1;
                    byte[] slideBytes = ReadZipEntryBytes(slides[i], ref totalRead);
                    var slideBody = new StringBuilder();
                    ReadSlideXml(slideBytes, slideBody, limit - sb.Length);
                    string sText = slideBody.ToString().Trim();
                    if (sText.Length == 0) continue;
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append("=== Slide ");
                    sb.Append(slideNum.ToString(CultureInfo.InvariantCulture));
                    sb.Append(" ===\n");
                    sb.Append(sText);
                }
                return sb.ToString();
            }
        } finally {
            if (fs != null) fs.Dispose();
        }
    }

    static void ReadSlideXml(byte[] xmlBytes, StringBuilder sb, int maxLen) {
        if (xmlBytes == null || xmlBytes.Length == 0 || maxLen <= 0) return;
        using (XmlReader xr = CreateSafeXmlReader(xmlBytes)) {
            bool inText = false;
            bool paraHasText = false;
            while (xr.Read() && sb.Length < maxLen) {
                XmlNodeType nt = xr.NodeType;
                if (nt == XmlNodeType.Element) {
                    string local = xr.LocalName;
                    string ns = xr.NamespaceURI ?? "";
                    bool isDrawingMl = ns.IndexOf("drawingml", StringComparison.OrdinalIgnoreCase) >= 0 || xr.Prefix == "a";
                    if (isDrawingMl && local == "t" && !xr.IsEmptyElement) {
                        inText = true;
                    } else if (isDrawingMl && local == "br") {
                        sb.Append('\n');
                        paraHasText = true;
                    } else if (isDrawingMl && local == "p") {
                        paraHasText = false;
                    }
                } else if (nt == XmlNodeType.Text || nt == XmlNodeType.SignificantWhitespace || nt == XmlNodeType.Whitespace) {
                    if (inText) {
                        sb.Append(xr.Value);
                        if (xr.Value.Length > 0) paraHasText = true;
                    }
                } else if (nt == XmlNodeType.EndElement) {
                    string local = xr.LocalName;
                    if (local == "t") {
                        inText = false;
                    } else if (local == "p" && paraHasText) {
                        sb.Append('\n');
                        paraHasText = false;
                    }
                }
            }
        }
    }

    // ==================== ODT ====================

    static string ReadOdt(string path, int maxChars) {
        FileStream fs = null;
        try {
            using (ZipArchive zip = OpenZipRead(path, out fs)) {
                long totalRead = 0;
                int limit = maxChars + 128;
                ZipArchiveEntry content = FindEntryIgnoreCase(zip, "content.xml");
                if (content == null) return "";
                byte[] bytes = ReadZipEntryBytes(content, ref totalRead);
                var sb = new StringBuilder();
                using (XmlReader xr = CreateSafeXmlReader(bytes)) {
                    int paraDepth = 0;
                    bool paraHasText = false;
                    while (xr.Read() && sb.Length < limit) {
                        XmlNodeType nt = xr.NodeType;
                        if (nt == XmlNodeType.Element) {
                            string local = xr.LocalName;
                            string ns = xr.NamespaceURI ?? "";
                            bool isTextNs = ns.IndexOf("opendocument", StringComparison.OrdinalIgnoreCase) >= 0 || xr.Prefix == "text";
                            if (isTextNs && (local == "p" || local == "h")) {
                                if (paraDepth == 0) paraHasText = false;
                                if (!xr.IsEmptyElement) paraDepth++;
                            } else if (paraDepth > 0 && isTextNs && local == "s") {
                                int count = 1;
                                string cAttr = xr.GetAttribute("c", ns);
                                if (String.IsNullOrEmpty(cAttr)) cAttr = xr.GetAttribute("text:c");
                                int parsed;
                                if (!String.IsNullOrEmpty(cAttr) && Int32.TryParse(cAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) && parsed > 0) {
                                    count = Math.Min(parsed, 16);
                                }
                                sb.Append(' ', count);
                                paraHasText = true;
                            } else if (paraDepth > 0 && isTextNs && local == "tab") {
                                sb.Append('\t');
                                paraHasText = true;
                            } else if (paraDepth > 0 && isTextNs && local == "line-break") {
                                sb.Append('\n');
                                paraHasText = true;
                            }
                        } else if (nt == XmlNodeType.Text || nt == XmlNodeType.SignificantWhitespace || nt == XmlNodeType.Whitespace) {
                            if (paraDepth > 0) {
                                sb.Append(xr.Value);
                                if (xr.Value.Length > 0) paraHasText = true;
                            }
                        } else if (nt == XmlNodeType.EndElement) {
                            string local = xr.LocalName;
                            string ns = xr.NamespaceURI ?? "";
                            bool isTextNs = ns.IndexOf("opendocument", StringComparison.OrdinalIgnoreCase) >= 0 || xr.Prefix == "text";
                            if (isTextNs && (local == "p" || local == "h") && paraDepth > 0) {
                                paraDepth--;
                                if (paraDepth == 0 && paraHasText) {
                                    sb.Append('\n');
                                    paraHasText = false;
                                }
                            }
                        }
                    }
                }
                return sb.ToString();
            }
        } finally {
            if (fs != null) fs.Dispose();
        }
    }

    // ==================== PDF (Pure .NET + WinRT OCR fallback) ====================

    static string ReadPdf(string path, int maxChars) {
        string extracted = "";
        try {
            var fi = new FileInfo(path);
            if (fi.Exists && fi.Length > 0 && fi.Length <= MaxPdfFileBytes) {
                byte[] pdfBytes = ReadFileBytesShared(path, MaxPdfFileBytes);
                if (pdfBytes != null && pdfBytes.Length > 0) {
                    extracted = CleanExtractedText(ExtractPdfText(pdfBytes, maxChars));
                }
            }
        } catch (Exception) {
            extracted = "";
        }

        if (extracted.Length >= MinPdfTextChars && CountAlphaNum(extracted) >= MinPdfAlphaNumChars) {
            return extracted;
        }

        string ocrText = OcrPdfPages(path, MaxPdfOcrPages, maxChars);
        string cleanOcr = CleanExtractedText(ocrText);
        if (CountAlphaNum(cleanOcr) > CountAlphaNum(extracted)) {
            return cleanOcr;
        }
        return extracted.Length > 0 ? extracted : cleanOcr;
    }

    static byte[] ReadFileBytesShared(string path, int maxBytes) {
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
            if (fs.Length > maxBytes) return null;
            int expected = (int)fs.Length;
            byte[] buf = new byte[Math.Max(0, expected)];
            int offset = 0;
            while (offset < buf.Length) {
                int n = fs.Read(buf, offset, buf.Length - offset);
                if (n <= 0) break;
                offset += n;
            }
            if (offset == buf.Length) return buf;
            byte[] trimmed = new byte[offset];
            System.Buffer.BlockCopy(buf, 0, trimmed, 0, offset);
            return trimmed;
        }
    }

    static string ExtractPdfText(byte[] data, int maxChars) {
        var sb = new StringBuilder();
        int streamsProcessed = 0;
        int limit = maxChars + 128;
        int pos = 0;
        int totalLen = data.Length;

        while (pos < totalLen && streamsProcessed < MaxPdfStreams && sb.Length < limit) {
            int kw = IndexOfAscii(data, "stream", pos, totalLen);
            if (kw < 0) break;
            int afterKw = kw + 6;
            if (afterKw >= totalLen) break;

            // Verify token boundary before "stream"
            if (kw > 0 && !IsPdfDelimiterOrWs(data[kw - 1])) {
                pos = afterKw;
                continue;
            }

            // Per PDF spec, stream keyword is followed by CRLF or LF (tolerate lone CR)
            int streamStart;
            if (data[afterKw] == '\r' && afterKw + 1 < totalLen && data[afterKw + 1] == '\n') {
                streamStart = afterKw + 2;
            } else if (data[afterKw] == '\n' || data[afterKw] == '\r') {
                streamStart = afterKw + 1;
            } else {
                pos = afterKw;
                continue;
            }

            // Inspect preceding dictionary
            int dictSearchStart = Math.Max(0, kw - 2048);
            string dictText = DecodeAsciiSlice(data, dictSearchStart, kw - dictSearchStart);
            int lastDictOpen = dictText.LastIndexOf("<<", StringComparison.Ordinal);
            if (lastDictOpen >= 0) {
                dictText = dictText.Substring(lastDictOpen);
            }

            int streamEnd = -1;
            int dictLen = ParsePdfDictLength(dictText);
            if (dictLen >= 0 && streamStart + dictLen <= totalLen) {
                int checkPos = streamStart + dictLen;
                while (checkPos < totalLen && (data[checkPos] == '\r' || data[checkPos] == '\n' || data[checkPos] == ' ')) {
                    checkPos++;
                }
                if (MatchesAsciiAt(data, "endstream", checkPos)) {
                    streamEnd = streamStart + dictLen;
                    pos = checkPos + 9;
                }
            }
            if (streamEnd < 0) {
                int endKw = IndexOfAscii(data, "endstream", streamStart, totalLen);
                if (endKw < 0) break;
                streamEnd = endKw;
                if (streamEnd > streamStart && data[streamEnd - 1] == '\n') {
                    streamEnd--;
                    if (streamEnd > streamStart && data[streamEnd - 1] == '\r') streamEnd--;
                } else if (streamEnd > streamStart && data[streamEnd - 1] == '\r') {
                    streamEnd--;
                }
                pos = endKw + 9;
            }

            int rawLen = streamEnd - streamStart;
            if (rawLen <= 0) continue;

            bool isFlate;
            if (!IsSupportedPdfStream(dictText, out isFlate)) {
                continue;
            }

            streamsProcessed++;
            byte[] decoded;
            if (isFlate) {
                decoded = InflateBounded(data, streamStart, rawLen, MaxPdfDecodedStreamBytes);
            } else {
                int copyLen = Math.Min(rawLen, MaxPdfDecodedStreamBytes);
                decoded = new byte[copyLen];
                System.Buffer.BlockCopy(data, streamStart, decoded, 0, copyLen);
            }
            if (decoded == null || decoded.Length == 0) continue;

            string chunk = ExtractTextFromContentStream(decoded, limit - sb.Length);
            if (chunk.Length > 0) {
                if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                sb.Append(chunk);
            }
        }
        return sb.ToString();
    }

    static int ParsePdfDictLength(string dictText) {
        if (String.IsNullOrEmpty(dictText)) return -1;
        Match m = PdfLengthRegex.Match(dictText);
        if (!m.Success) return -1;
        int len;
        if (Int32.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out len) && len >= 0) {
            return len;
        }
        return -1;
    }

    static bool IsSupportedPdfStream(string dictText, out bool isFlate) {
        isFlate = false;
        if (String.IsNullOrEmpty(dictText)) return true;
        if (PdfSkipDictRegex.IsMatch(dictText)) return false;

        if (!PdfFilterRegex.IsMatch(dictText)) {
            return true;
        }

        Match arr = PdfFilterArrayRegex.Match(dictText);
        if (arr.Success) {
            string inside = arr.Groups[1].Value.Trim();
            string[] names = inside.Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (names.Length == 1 && PdfFlateRegex.IsMatch(names[0])) {
                isFlate = true;
                return true;
            }
            return false;
        }

        if (PdfFlateRegex.IsMatch(dictText)) {
            isFlate = true;
            return true;
        }
        return false;
    }

    static byte[] InflateBounded(byte[] data, int offset, int length, int maxOutputBytes) {
        if (length <= 0) return null;
        int start = offset;
        int count = length;

        // PDF FlateDecode streams normally start with a 2-byte zlib header (RFC 1950).
        if (count >= 2) {
            int cmf = data[start];
            int flg = data[start + 1];
            bool isZlibHeader = ((cmf & 0x0F) == 8) && ((cmf >> 4) <= 7) && (((cmf * 256) + flg) % 31 == 0);
            if (isZlibHeader) {
                start += 2;
                count -= 2;
                if ((flg & 0x20) != 0) {
                    // Preset dictionary flag (FDICT) is rare and unsupported here.
                    return null;
                }
            }
        }
        if (count <= 0) return null;

        try {
            using (var input = new MemoryStream(data, start, count, false))
            using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream()) {
                byte[] buf = new byte[8192];
                int total = 0;
                while (total < maxOutputBytes) {
                    int want = Math.Min(buf.Length, maxOutputBytes - total);
                    int n = deflate.Read(buf, 0, want);
                    if (n <= 0) break;
                    output.Write(buf, 0, n);
                    total += n;
                }
                return output.ToArray();
            }
        } catch (Exception) {
            return null;
        }
    }

    static string ExtractTextFromContentStream(byte[] stream, int maxChars) {
        var sb = new StringBuilder();
        int i = 0;
        int len = stream.Length;
        bool inText = false;
        string lastStr = null;
        var arrayParts = new List<string>();
        bool inArray = false;
        var nums = new List<double>();
        double lastTmY = Double.NaN;

        while (i < len && sb.Length < maxChars) {
            byte b = stream[i];
            if (b == ' ' || b == '\t' || b == '\r' || b == '\n' || b == '\f' || b == 0) {
                i++;
                continue;
            }
            // Comment
            if (b == '%') {
                while (i < len && stream[i] != '\n' && stream[i] != '\r') i++;
                continue;
            }
            // Literal string
            if (b == '(') {
                string s = ReadPdfLiteralString(stream, ref i);
                if (inText) {
                    if (inArray) arrayParts.Add(s);
                    else lastStr = s;
                }
                continue;
            }
            // Dictionary open << or hex string <...>
            if (b == '<') {
                if (i + 1 < len && stream[i + 1] == '<') {
                    i += 2;
                    continue;
                }
                string s = ReadPdfHexString(stream, ref i);
                if (inText) {
                    if (inArray) arrayParts.Add(s);
                    else lastStr = s;
                }
                continue;
            }
            if (b == '>') {
                if (i + 1 < len && stream[i + 1] == '>') i += 2;
                else i++;
                continue;
            }
            if (b == '[') {
                inArray = true;
                arrayParts.Clear();
                i++;
                continue;
            }
            if (b == ']') {
                inArray = false;
                i++;
                continue;
            }
            // Name object
            if (b == '/') {
                i++;
                while (i < len && !IsPdfDelimiterOrWs(stream[i])) i++;
                continue;
            }
            // Number
            if ((b >= '0' && b <= '9') || b == '-' || b == '+' || b == '.') {
                int ns = i;
                i++;
                while (i < len && ((stream[i] >= '0' && stream[i] <= '9') || stream[i] == '.')) i++;
                if (inText) {
                    string numStr = DecodeAsciiSlice(stream, ns, i - ns);
                    double num;
                    if (Double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out num)) {
                        if (inArray) {
                            if (num < -120.0 && arrayParts.Count > 0 && arrayParts[arrayParts.Count - 1] != " ") {
                                arrayParts.Add(" ");
                            }
                        } else {
                            nums.Add(num);
                            if (nums.Count > 8) nums.RemoveAt(0);
                        }
                    }
                }
                continue;
            }
            // Quotes ' and " operators
            if (b == '\'' || b == '"') {
                i++;
                if (inText) {
                    if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                    if (lastStr != null) {
                        sb.Append(lastStr);
                        lastStr = null;
                    }
                    nums.Clear();
                }
                continue;
            }
            // Operator word
            int os = i;
            while (i < len && !IsPdfDelimiterOrWs(stream[i])) i++;
            if (i == os) {
                i++;
                continue;
            }
            string op = DecodeAsciiSlice(stream, os, i - os);
            if (op == "BT") {
                inText = true;
                lastStr = null;
                inArray = false;
                arrayParts.Clear();
                nums.Clear();
                lastTmY = Double.NaN;
            } else if (op == "ET") {
                if (inText && sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                inText = false;
                lastStr = null;
                inArray = false;
                arrayParts.Clear();
                nums.Clear();
            } else if (inText) {
                if (op == "Tj") {
                    if (lastStr != null) {
                        sb.Append(lastStr);
                        lastStr = null;
                    }
                    nums.Clear();
                } else if (op == "TJ") {
                    for (int k = 0; k < arrayParts.Count; k++) sb.Append(arrayParts[k]);
                    arrayParts.Clear();
                    nums.Clear();
                } else if (op == "T*") {
                    if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                    nums.Clear();
                } else if (op == "Td" || op == "TD") {
                    if (nums.Count >= 2) {
                        double tx = nums[nums.Count - 2];
                        double ty = nums[nums.Count - 1];
                        if (Math.Abs(ty) > 0.5) {
                            if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                        } else if (tx > 2.0 && sb.Length > 0 && sb[sb.Length - 1] != ' ' && sb[sb.Length - 1] != '\n') {
                            sb.Append(' ');
                        }
                    }
                    nums.Clear();
                } else if (op == "Tm") {
                    if (nums.Count >= 6) {
                        double y = nums[nums.Count - 1];
                        if (!Double.IsNaN(lastTmY) && Math.Abs(y - lastTmY) > 1.5) {
                            if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                        } else if (!Double.IsNaN(lastTmY) && sb.Length > 0 && sb[sb.Length - 1] != ' ' && sb[sb.Length - 1] != '\n') {
                            sb.Append(' ');
                        }
                        lastTmY = y;
                    }
                    nums.Clear();
                } else {
                    nums.Clear();
                }
            }
        }
        return sb.ToString();
    }

    static string ReadPdfLiteralString(byte[] data, ref int index) {
        var bytes = new List<byte>();
        int len = data.Length;
        index++; // skip '('
        int depth = 1;
        while (index < len && depth > 0) {
            byte b = data[index++];
            if (b == '\\') {
                if (index >= len) break;
                byte esc = data[index++];
                if (esc == 'n') bytes.Add((byte)'\n');
                else if (esc == 'r') bytes.Add((byte)'\r');
                else if (esc == 't') bytes.Add((byte)'\t');
                else if (esc == 'b') bytes.Add((byte)'\b');
                else if (esc == 'f') bytes.Add((byte)'\f');
                else if (esc == '(' || esc == ')' || esc == '\\') bytes.Add(esc);
                else if (esc == '\r') {
                    if (index < len && data[index] == '\n') index++;
                } else if (esc == '\n') {
                    // line continuation
                } else if (esc >= '0' && esc <= '7') {
                    int oct = esc - '0';
                    if (index < len && data[index] >= '0' && data[index] <= '7') {
                        oct = oct * 8 + (data[index++] - '0');
                        if (index < len && data[index] >= '0' && data[index] <= '7') {
                            oct = oct * 8 + (data[index++] - '0');
                        }
                    }
                    bytes.Add((byte)(oct & 0xFF));
                } else {
                    bytes.Add(esc);
                }
            } else if (b == '(') {
                depth++;
                bytes.Add(b);
            } else if (b == ')') {
                depth--;
                if (depth > 0) bytes.Add(b);
            } else if (b == '\r') {
                if (index < len && data[index] == '\n') index++;
                bytes.Add((byte)'\n');
            } else {
                bytes.Add(b);
            }
        }
        return DecodePdfBytes(bytes.ToArray());
    }

    static string ReadPdfHexString(byte[] data, ref int index) {
        var bytes = new List<byte>();
        int len = data.Length;
        index++; // skip '<'
        int high = -1;
        while (index < len) {
            byte b = data[index++];
            if (b == '>') break;
            int nib = HexValue(b);
            if (nib < 0) continue;
            if (high < 0) {
                high = nib;
            } else {
                bytes.Add((byte)((high << 4) | nib));
                high = -1;
            }
        }
        if (high >= 0) {
            bytes.Add((byte)(high << 4));
        }
        return DecodePdfBytes(bytes.ToArray());
    }

    static int HexValue(byte b) {
        if (b >= '0' && b <= '9') return b - '0';
        if (b >= 'a' && b <= 'f') return b - 'a' + 10;
        if (b >= 'A' && b <= 'F') return b - 'A' + 10;
        return -1;
    }

    static string DecodePdfBytes(byte[] bytes) {
        if (bytes == null || bytes.Length == 0) return "";
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }
        if (bytes.Length >= 4 && (bytes.Length % 2 == 0)) {
            int pairs = bytes.Length / 2;
            int zeroHighAsciiLow = 0;
            for (int i = 0; i < bytes.Length; i += 2) {
                byte hi = bytes[i];
                byte lo = bytes[i + 1];
                if (hi == 0 && (lo == '\t' || lo == '\r' || lo == '\n' || (lo >= 0x20 && lo <= 0x7E))) {
                    zeroHighAsciiLow++;
                }
            }
            if (zeroHighAsciiLow * 4 >= pairs * 3) {
                return Encoding.BigEndianUnicode.GetString(bytes);
            }
        }
        return PdfTextEncoding.GetString(bytes);
    }

    static bool IsPdfDelimiterOrWs(byte b) {
        return b == ' ' || b == '\t' || b == '\r' || b == '\n' || b == '\f' || b == 0 ||
               b == '(' || b == ')' || b == '<' || b == '>' || b == '[' || b == ']' ||
               b == '{' || b == '}' || b == '/' || b == '%';
    }

    static int IndexOfAscii(byte[] data, string needle, int startIndex, int endIndex) {
        int nLen = needle.Length;
        int limit = endIndex - nLen;
        byte first = (byte)needle[0];
        for (int i = startIndex; i <= limit; i++) {
            if (data[i] != first) continue;
            bool ok = true;
            for (int j = 1; j < nLen; j++) {
                if (data[i + j] != (byte)needle[j]) {
                    ok = false;
                    break;
                }
            }
            if (ok) return i;
        }
        return -1;
    }

    static bool MatchesAsciiAt(byte[] data, string needle, int index) {
        if (index < 0 || index + needle.Length > data.Length) return false;
        for (int i = 0; i < needle.Length; i++) {
            if (data[index + i] != (byte)needle[i]) return false;
        }
        return true;
    }

    static string DecodeAsciiSlice(byte[] data, int offset, int length) {
        if (length <= 0) return "";
        return Encoding.ASCII.GetString(data, offset, length);
    }

    // ==================== WinRT OCR Helpers ====================

    sealed class OcrLineData {
        internal string Text;
        internal Rectangle Bounds;
        internal readonly List<OcrHit> Words;

        internal OcrLineData() {
            Text = "";
            Bounds = Rectangle.Empty;
            Words = new List<OcrHit>();
        }
    }

    static T RunWithTimeout<T>(Func<T> work, int timeoutMs, T fallback) {
        Task<T> task = Task.Run<T>(delegate {
            try {
                return work();
            } catch (Exception) {
                return fallback;
            }
        });
        try {
            if (task.Wait(timeoutMs)) {
                return task.Result;
            }
        } catch (Exception) {
            return fallback;
        }
        task.ContinueWith(delegate(Task<T> t) {
            var ignore = t.Exception;
        }, TaskContinuationOptions.OnlyOnFaulted);
        return fallback;
    }

    static T WaitWinRt<T>(IAsyncOperation<T> op, CancellationToken token) {
        return op.AsTask<T>(token).GetAwaiter().GetResult();
    }

    static void WaitWinRt(IAsyncAction action, CancellationToken token) {
        action.AsTask(token).GetAwaiter().GetResult();
    }

    static OcrEngine CreateOcrEngine() {
        OcrEngine engine = null;
        try { engine = OcrEngine.TryCreateFromUserProfileLanguages(); } catch (Exception) { }
        if (engine != null) return engine;

        try {
            var enUs = new Language("en-US");
            if (OcrEngine.IsLanguageSupported(enUs)) {
                engine = OcrEngine.TryCreateFromLanguage(enUs);
            }
        } catch (Exception) { }
        if (engine != null) return engine;

        try {
            IReadOnlyList<Language> available = OcrEngine.AvailableRecognizerLanguages;
            if (available != null && available.Count > 0) {
                engine = OcrEngine.TryCreateFromLanguage(available[0]);
            }
        } catch (Exception) { }
        return engine;
    }

    static InMemoryRandomAccessStream BytesToRandomAccessStream(byte[] bytes, CancellationToken token) {
        var ras = new InMemoryRandomAccessStream();
        DataWriter writer = null;
        try {
            writer = new DataWriter(ras.GetOutputStreamAt(0));
            writer.WriteBytes(bytes);
            WaitWinRt<uint>(writer.StoreAsync(), token);
            WaitWinRt<bool>(writer.FlushAsync(), token);
            writer.DetachStream();
            ras.Seek(0);
            return ras;
        } catch (Exception) {
            ras.Dispose();
            throw;
        } finally {
            if (writer != null) writer.Dispose();
        }
    }

    static byte[] EncodeBitmapPng(Bitmap bmp) {
        try {
            using (var ms = new MemoryStream()) {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        } catch (Exception) {
            return null;
        }
    }

    static string OcrImageFile(string path, int maxChars) {
        try {
            byte[] bytes = ReadFileBytesShared(path, MaxImageFileBytes);
            if (bytes == null || bytes.Length == 0) return "";
            string ext = GetExt(path);
            bool isTiff = ext == ".tif" || ext == ".tiff";

            var text = RunWithTimeout<string>(delegate {
                using (var cts = new CancellationTokenSource(DefaultOcrTimeoutMs)) {
                    OcrEngine engine = CreateOcrEngine();
                    if (engine == null) return "";
                    try {
                        return OcrEncodedBytesToText(bytes, engine, cts.Token, isTiff ? MaxTiffOcrFrames : 1, maxChars);
                    } catch (Exception) {
                        // Fallback via GDI+ PNG conversion for unusual BMP/GIF/TIFF variants.
                        if (ext == ".webp") return "";
                        using (var ms = new MemoryStream(bytes, false))
                        using (var bmp = new Bitmap(ms)) {
                            byte[] png = EncodeBitmapPng(bmp);
                            if (png == null || png.Length == 0) return "";
                            return OcrEncodedBytesToText(png, engine, cts.Token, 1, maxChars);
                        }
                    }
                }
            }, DefaultOcrTimeoutMs + 1000, "");
            return text ?? "";
        } catch (Exception) {
            return "";
        }
    }

    static string OcrEncodedBytesToText(byte[] bytes, OcrEngine engine, CancellationToken token, int maxFrames, int maxChars) {
        using (InMemoryRandomAccessStream ras = BytesToRandomAccessStream(bytes, token)) {
            BitmapDecoder decoder = WaitWinRt<BitmapDecoder>(BitmapDecoder.CreateAsync(ras), token);
            uint frames = decoder.FrameCount;
            if (frames == 0) return "";
            uint count = Math.Min(frames, (uint)Math.Max(1, maxFrames));
            uint maxDim = Math.Max(1024u, OcrEngine.MaxImageDimension);
            var sb = new StringBuilder();

            for (uint f = 0; f < count && sb.Length < maxChars + 64; f++) {
                BitmapFrame frame = WaitWinRt<BitmapFrame>(decoder.GetFrameAsync(f), token);
                uint fw = frame.PixelWidth;
                uint fh = frame.PixelHeight;
                var transform = new BitmapTransform();
                if (fw > maxDim || fh > maxDim) {
                    double scale = Math.Min((double)maxDim / (double)fw, (double)maxDim / (double)fh);
                    transform.ScaledWidth = Math.Max(1u, (uint)Math.Floor(fw * scale));
                    transform.ScaledHeight = Math.Max(1u, (uint)Math.Floor(fh * scale));
                }
                using (SoftwareBitmap sbmp = WaitWinRt<SoftwareBitmap>(
                    frame.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage),
                    token)) {
                    OcrResult ocr = WaitWinRt<OcrResult>(engine.RecognizeAsync(sbmp), token);
                    if (ocr == null || ocr.Lines == null) continue;
                    if (count > 1) {
                        if (sb.Length > 0) sb.Append('\n');
                        sb.Append("--- Page ");
                        sb.Append((f + 1u).ToString(CultureInfo.InvariantCulture));
                        sb.Append(" ---\n");
                    }
                    for (int i = 0; i < ocr.Lines.Count; i++) {
                        OcrLine line = ocr.Lines[i];
                        if (line == null || String.IsNullOrWhiteSpace(line.Text)) continue;
                        if (sb.Length > 0 && sb[sb.Length - 1] != '\n') sb.Append('\n');
                        sb.Append(line.Text.Trim());
                        if (sb.Length >= maxChars + 64) break;
                    }
                }
            }
            return sb.ToString();
        }
    }

    static List<OcrLineData> OcrImageBytesCore(byte[] pngBytes, int origWidth, int origHeight, bool includeWords, bool respectExif) {
        using (var cts = new CancellationTokenSource(DefaultOcrTimeoutMs)) {
            CancellationToken token = cts.Token;
            OcrEngine engine = CreateOcrEngine();
            if (engine == null) return new List<OcrLineData>();

            uint maxDim = Math.Max(1024u, OcrEngine.MaxImageDimension);
            double scaleX = 1.0;
            double scaleY = 1.0;
            var transform = new BitmapTransform();
            if ((uint)origWidth > maxDim || (uint)origHeight > maxDim) {
                double scale = Math.Min((double)maxDim / (double)origWidth, (double)maxDim / (double)origHeight);
                uint tw = Math.Max(1u, (uint)Math.Floor(origWidth * scale));
                uint th = Math.Max(1u, (uint)Math.Floor(origHeight * scale));
                transform.ScaledWidth = tw;
                transform.ScaledHeight = th;
                scaleX = (double)origWidth / (double)tw;
                scaleY = (double)origHeight / (double)th;
            }

            ExifOrientationMode exifMode = respectExif ? ExifOrientationMode.RespectExifOrientation : ExifOrientationMode.IgnoreExifOrientation;
            using (InMemoryRandomAccessStream ras = BytesToRandomAccessStream(pngBytes, token)) {
                BitmapDecoder decoder = WaitWinRt<BitmapDecoder>(BitmapDecoder.CreateAsync(ras), token);
                using (SoftwareBitmap sbmp = WaitWinRt<SoftwareBitmap>(
                    decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform, exifMode, ColorManagementMode.DoNotColorManage),
                    token)) {
                    OcrResult ocr = WaitWinRt<OcrResult>(engine.RecognizeAsync(sbmp), token);
                    return ConvertOcrLines(ocr, origWidth, origHeight, scaleX, scaleY, includeWords);
                }
            }
        }
    }

    static List<OcrLineData> ConvertOcrLines(OcrResult ocr, int origWidth, int origHeight, double scaleX, double scaleY, bool includeWords) {
        var list = new List<OcrLineData>();
        if (ocr == null || ocr.Lines == null) return list;

        for (int i = 0; i < ocr.Lines.Count; i++) {
            OcrLine line = ocr.Lines[i];
            if (line == null || String.IsNullOrWhiteSpace(line.Text)) continue;
            var data = new OcrLineData();
            data.Text = line.Text.Trim();
            Rectangle lineRect = Rectangle.Empty;

            if (line.Words != null) {
                for (int w = 0; w < line.Words.Count; w++) {
                    OcrWord word = line.Words[w];
                    if (word == null) continue;
                    Rect wr = word.BoundingRect;
                    int x = (int)Math.Floor(wr.X * scaleX);
                    int y = (int)Math.Floor(wr.Y * scaleY);
                    int right = (int)Math.Ceiling((wr.X + wr.Width) * scaleX);
                    int bottom = (int)Math.Ceiling((wr.Y + wr.Height) * scaleY);
                    Rectangle rect = ClampRect(Rectangle.FromLTRB(x, y, right, bottom), origWidth, origHeight);
                    if (!rect.IsEmpty) {
                        lineRect = lineRect.IsEmpty ? rect : UnionRects(lineRect, rect);
                    }
                    if (includeWords && !String.IsNullOrWhiteSpace(word.Text)) {
                        data.Words.Add(new OcrHit(word.Text, rect));
                    }
                }
            }

            data.Bounds = lineRect;
            list.Add(data);
        }
        return list;
    }

    static string OcrPdfPages(string path, int maxPages, int maxChars) {
        string fullPath;
        try { fullPath = Path.GetFullPath(path); } catch (Exception) { return ""; }
        if (!File.Exists(fullPath)) return "";

        var text = RunWithTimeout<string>(delegate {
            using (var cts = new CancellationTokenSource(PdfOcrTimeoutMs)) {
                CancellationToken token = cts.Token;
                OcrEngine engine = CreateOcrEngine();
                if (engine == null) return "";

                StorageFile file = WaitWinRt<StorageFile>(StorageFile.GetFileFromPathAsync(fullPath), token);
                PdfDocument doc = WaitWinRt<PdfDocument>(PdfDocument.LoadFromFileAsync(file), token);
                if (doc == null || doc.IsPasswordProtected || doc.PageCount == 0) return "";

                uint pageLimit = Math.Min(doc.PageCount, (uint)Math.Max(1, maxPages));
                uint maxDim = Math.Max(1024u, Math.Min(OcrEngine.MaxImageDimension, 2400u));
                var sb = new StringBuilder();

                for (uint p = 0; p < pageLimit && sb.Length < maxChars + 64; p++) {
                    using (PdfPage page = doc.GetPage(p)) {
                        Windows.Foundation.Size sz = page.Size;
                        double pw = Math.Max(1.0, sz.Width);
                        double ph = Math.Max(1.0, sz.Height);
                        double targetScale = 2.0;
                        double maxScale = Math.Min((double)maxDim / pw, (double)maxDim / ph);
                        double scale = Math.Min(targetScale, maxScale);
                        if (scale <= 0.1) scale = 1.0;

                        var opts = new PdfPageRenderOptions();
                        opts.DestinationWidth = Math.Max(1u, (uint)Math.Round(pw * scale));
                        opts.DestinationHeight = Math.Max(1u, (uint)Math.Round(ph * scale));
                        opts.BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255);

                        using (var ras = new InMemoryRandomAccessStream()) {
                            WaitWinRt(page.RenderToStreamAsync(ras, opts), token);
                            ras.Seek(0);
                            BitmapDecoder decoder = WaitWinRt<BitmapDecoder>(BitmapDecoder.CreateAsync(ras), token);
                            using (SoftwareBitmap sbmp = WaitWinRt<SoftwareBitmap>(
                                decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied),
                                token)) {
                                OcrResult ocr = WaitWinRt<OcrResult>(engine.RecognizeAsync(sbmp), token);
                                if (ocr == null || ocr.Lines == null) continue;
                                var pageText = new StringBuilder();
                                for (int i = 0; i < ocr.Lines.Count; i++) {
                                    OcrLine line = ocr.Lines[i];
                                    if (line == null || String.IsNullOrWhiteSpace(line.Text)) continue;
                                    if (pageText.Length > 0) pageText.Append('\n');
                                    pageText.Append(line.Text.Trim());
                                }
                                if (pageText.Length > 0) {
                                    if (sb.Length > 0) sb.Append('\n');
                                    if (pageLimit > 1) {
                                        sb.Append("--- Page ");
                                        sb.Append((p + 1u).ToString(CultureInfo.InvariantCulture));
                                        sb.Append(" ---\n");
                                    }
                                    sb.Append(pageText.ToString());
                                }
                            }
                        }
                    }
                }
                return sb.ToString();
            }
        }, PdfOcrTimeoutMs + 2000, "");
        return text ?? "";
    }

    // ==================== Matching & Geometry Helpers ====================

    static Rectangle ClampRect(Rectangle r, int width, int height) {
        if (r.Width <= 0 || r.Height <= 0 || width <= 0 || height <= 0) return Rectangle.Empty;
        int left = Math.Max(0, r.Left);
        int top = Math.Max(0, r.Top);
        int right = Math.Min(width, r.Right);
        int bottom = Math.Min(height, r.Bottom);
        if (right <= left || bottom <= top) return Rectangle.Empty;
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    static Rectangle UnionRects(Rectangle a, Rectangle b) {
        if (a.IsEmpty) return b;
        if (b.IsEmpty) return a;
        return Rectangle.FromLTRB(
            Math.Min(a.Left, b.Left),
            Math.Min(a.Top, b.Top),
            Math.Max(a.Right, b.Right),
            Math.Max(a.Bottom, b.Bottom));
    }

    static string NormalizeForMatch(string s) {
        if (String.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder(s.Length);
        bool prevSpace = true;
        for (int i = 0; i < s.Length; i++) {
            char c = s[i];
            if (c == '&' || c == ':' || c == '*') continue;
            if (Char.IsWhiteSpace(c)) {
                if (!prevSpace) {
                    sb.Append(' ');
                    prevSpace = true;
                }
                continue;
            }
            sb.Append(Char.ToLowerInvariant(c));
            prevSpace = false;
        }
        return sb.ToString().Trim();
    }

    static string[] SplitTokens(string normalized) {
        if (String.IsNullOrEmpty(normalized)) return new string[0];
        return normalized.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
    }

    static double CenterDistanceSq(Rectangle a, Rectangle b) {
        double ax = a.Left + a.Width * 0.5;
        double ay = a.Top + a.Height * 0.5;
        double bx = b.Left + b.Width * 0.5;
        double by = b.Top + b.Height * 0.5;
        double dx = ax - bx;
        double dy = ay - by;
        return dx * dx + dy * dy;
    }

    static bool IsBetterCandidate(
        int tier, int lenDiff, long area, Rectangle rect,
        int bestTier, int bestLenDiff, long bestArea, Rectangle bestRect,
        Rectangle? nearHint) {
        if (bestRect.IsEmpty) return true;
        if (tier != bestTier) return tier < bestTier;
        if (nearHint.HasValue) {
            double d = CenterDistanceSq(rect, nearHint.Value);
            double bd = CenterDistanceSq(bestRect, nearHint.Value);
            if (Math.Abs(d - bd) > 1.0) return d < bd;
        }
        if (lenDiff != bestLenDiff) return lenDiff < bestLenDiff;
        if (area != bestArea) return area < bestArea;
        if (rect.Top != bestRect.Top) return rect.Top < bestRect.Top;
        return rect.Left < bestRect.Left;
    }

    static void ConsiderCandidate(
        int tier, int lenDiff, Rectangle rect,
        ref int bestTier, ref int bestLenDiff, ref long bestArea, ref Rectangle bestRect,
        Rectangle? nearHint) {
        if (rect.IsEmpty) return;
        long area = (long)rect.Width * (long)rect.Height;
        if (IsBetterCandidate(tier, lenDiff, area, rect, bestTier, bestLenDiff, bestArea, bestRect, nearHint)) {
            bestTier = tier;
            bestLenDiff = lenDiff;
            bestArea = area;
            bestRect = rect;
        }
    }

    static Rectangle FindBestMatch(List<OcrLineData> lines, string normQuery, string[] queryTokens, Rectangle? nearHint) {
        int bestTier = Int32.MaxValue;
        int bestLenDiff = Int32.MaxValue;
        long bestArea = Int64.MaxValue;
        Rectangle bestRect = Rectangle.Empty;

        for (int i = 0; i < lines.Count; i++) {
            OcrLineData line = lines[i];
            string normLine = NormalizeForMatch(line.Text);
            if (normLine.Length == 0) continue;

            // Tier 0: Exact full-line match
            if (normLine == normQuery && !line.Bounds.IsEmpty) {
                ConsiderCandidate(0, 0, line.Bounds, ref bestTier, ref bestLenDiff, ref bestArea, ref bestRect, nearHint);
            }

            // Prepare normalized words for exact word / contiguous phrase matching
            var wordNorms = new List<string>(line.Words.Count);
            var wordRects = new List<Rectangle>(line.Words.Count);
            for (int w = 0; w < line.Words.Count; w++) {
                string nw = NormalizeForMatch(line.Words[w].Text);
                Rectangle wr = line.Words[w].Bounds;
                if (nw.Length == 0 || wr.IsEmpty) continue;
                wordNorms.Add(nw);
                wordRects.Add(wr);

                // Tier 0: Exact single-word match
                if (nw == normQuery) {
                    ConsiderCandidate(0, 0, wr, ref bestTier, ref bestLenDiff, ref bestArea, ref bestRect, nearHint);
                } else if (nw.IndexOf(normQuery, StringComparison.Ordinal) >= 0) {
                    // Tier 3: Substring inside a single word
                    int diff = Math.Max(0, nw.Length - normQuery.Length);
                    ConsiderCandidate(3, diff, wr, ref bestTier, ref bestLenDiff, ref bestArea, ref bestRect, nearHint);
                }
            }

            // Tier 1: Exact contiguous multi-word phrase match inside a line
            if (queryTokens.Length >= 1 && wordNorms.Count >= queryTokens.Length) {
                int span = queryTokens.Length;
                for (int start = 0; start <= wordNorms.Count - span; start++) {
                    bool allMatch = true;
                    Rectangle union = Rectangle.Empty;
                    for (int k = 0; k < span; k++) {
                        if (wordNorms[start + k] != queryTokens[k]) {
                            allMatch = false;
                            break;
                        }
                        union = UnionRects(union, wordRects[start + k]);
                    }
                    if (allMatch && !union.IsEmpty) {
                        int tier = (span == 1) ? 0 : 1;
                        ConsiderCandidate(tier, 0, union, ref bestTier, ref bestLenDiff, ref bestArea, ref bestRect, nearHint);
                    }
                }
            }

            // Tier 2: Multi-word line containment (all query tokens present on this line)
            if (queryTokens.Length > 1 && !line.Bounds.IsEmpty) {
                string[] lineTokens = SplitTokens(normLine);
                bool allTokensFound = true;
                for (int q = 0; q < queryTokens.Length; q++) {
                    string qt = queryTokens[q];
                    bool found = false;
                    for (int lt = 0; lt < lineTokens.Length; lt++) {
                        if (lineTokens[lt] == qt || lineTokens[lt].IndexOf(qt, StringComparison.Ordinal) >= 0) {
                            found = true;
                            break;
                        }
                    }
                    if (!found) {
                        allTokensFound = false;
                        break;
                    }
                }
                if (allTokensFound) {
                    int diff = Math.Max(0, normLine.Length - normQuery.Length);
                    ConsiderCandidate(2, diff, line.Bounds, ref bestTier, ref bestLenDiff, ref bestArea, ref bestRect, nearHint);
                }
            }

            // Tier 4: Substring match on line text
            if (!line.Bounds.IsEmpty && normLine.IndexOf(normQuery, StringComparison.Ordinal) >= 0) {
                int diff = Math.Max(0, normLine.Length - normQuery.Length);
                ConsiderCandidate(4, diff, line.Bounds, ref bestTier, ref bestLenDiff, ref bestArea, ref bestRect, nearHint);
            }
        }

        return bestRect;
    }
}

}
