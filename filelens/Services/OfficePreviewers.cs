using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using filelens.Models;

namespace filelens.Services;

/// <summary>
/// Shared helpers for reading ZIP-based OOXML / ODF / EPUB packages without
/// any third-party library. Only forward-only reads, bounded to keep the UI responsive.
/// </summary>
internal static class ZipText
{
    public static XDocument? LoadXml(ZipArchive zip, string entryName)
    {
        var entry = zip.GetEntry(entryName) ??
                    zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(entryName, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return null;
        using var s = entry.Open();
        try { return XDocument.Load(s); }
        catch (System.Xml.XmlException) { return null; }
    }

    public static string? ReadText(ZipArchive zip, string entryName)
    {
        var entry = zip.GetEntry(entryName) ??
                    zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(entryName, StringComparison.OrdinalIgnoreCase));
        if (entry is null) return null;
        using var s = entry.Open();
        using var r = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return r.ReadToEnd();
    }

    public static async Task<string> ReadTextAsync(string path, CancellationToken ct, int cap = 4 * 1024 * 1024)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[8192];
        var sb = new StringBuilder();
        int total = 0;
        while (total < cap)
        {
            int n = await reader.ReadAsync(buffer, 0, buffer.Length);
            if (n == 0) break;
            ct.ThrowIfCancellationRequested();
            sb.Append(buffer, 0, n);
            total += n;
        }
        return sb.ToString();
    }
}

/// <summary>DOCX / ODT: extract paragraphs, headings and tables into styled blocks.</summary>
internal sealed class WordPreviewer : IPreviewer
{
    private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
    { ".docx", ".docm", ".dotx", ".odt", ".ott" };

    public bool CanHandle(FileItem item) => Exts.Contains(item.Extension);

    public Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var blocks = new List<DocBlock>();
        using var zip = ZipFile.OpenRead(item.FullPath);

        if (item.Extension.StartsWith(".od", StringComparison.OrdinalIgnoreCase))
        {
            var content = ZipText.LoadXml(zip, "content.xml");
            if (content is not null)
            {
                XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
                foreach (var el in content.Descendants().Where(e => e.Name.LocalName is "p" or "h"))
                {
                    var txt = string.Concat(el.DescendantNodes().OfType<XText>().Select(t => t.Value));
                    if (string.IsNullOrWhiteSpace(txt)) continue;
                    blocks.Add(new DocBlock(el.Name.LocalName == "h" ? "Heading" : "Body", txt.Trim()));
                    if (blocks.Count >= 600) break;
                }
            }
        }
        else
        {
            var doc = ZipText.LoadXml(zip, "word/document.xml");
            if (doc is not null)
            {
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                foreach (var p in doc.Descendants(w + "p"))
                {
                    var txt = string.Concat(p.Descendants(w + "t").Select(t => t.Value));
                    var style = p.Descendants(w + "pStyle").FirstOrDefault()?.Attribute(w + "val")?.Value ?? "";
                    var kind = style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase) || style.Contains("Title")
                        ? "Heading" : "Body";
                    if (!string.IsNullOrWhiteSpace(txt)) blocks.Add(new DocBlock(kind, txt.Trim()));
                    if (blocks.Count >= 600) break;
                }
            }
        }

        if (blocks.Count == 0)
            return Task.FromResult(PreviewResult.Placeholder(item, "文档中没有可提取的文本内容。"));

        return Task.FromResult(new PreviewResult
        {
            Kind = PreviewKind.Document,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {blocks.Count} 个段落 · {item.SizeText}",
            DocBlocks = blocks,
        });
    }
}

/// <summary>XLSX / ODS / CSV / TSV: parse into worksheets with headers and rows.</summary>
internal sealed class SpreadsheetPreviewer : IPreviewer
{
    private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
    { ".xlsx", ".xlsm", ".xltx", ".ods", ".ots", ".csv", ".tsv" };

    private const int MaxRows = 300;
    private const int MaxCols = 40;

    public bool CanHandle(FileItem item) => Exts.Contains(item.Extension);

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        if (item.Extension is ".csv" or ".tsv")
            return ParseDelimited(item, await ZipText.ReadTextAsync(item.FullPath, ct));

        ct.ThrowIfCancellationRequested();
        var sheets = new List<SheetData>();
        using var zip = ZipFile.OpenRead(item.FullPath);

        if (item.Extension.StartsWith(".od", StringComparison.OrdinalIgnoreCase))
            sheets.Add(ParseOds(zip));
        else
            sheets.AddRange(ParseXlsx(zip));

        var valid = sheets.Where(s => s.Rows.Count > 0 || s.Headers.Count > 0).ToList();
        if (valid.Count == 0)
            return PreviewResult.Placeholder(item, "工作簿中没有可读取的数据。");

        return new PreviewResult
        {
            Kind = PreviewKind.Spreadsheet,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {valid.Count} 个工作表 · {item.SizeText}",
            Sheets = valid,
        };
    }

    private static PreviewResult ParseDelimited(FileItem item, string text)
    {
        char sep = item.Extension == ".tsv" ? '\t' : ',';
        var lines = text.Split('\n').Take(MaxRows + 1).ToList();
        var rows = new List<IReadOnlyList<string>>();
        foreach (var line in lines)
        {
            var cells = SplitCsv(line.TrimEnd('\r'), sep);
            if (cells.Count > 0) rows.Add(cells.Take(MaxCols).ToList());
        }
        var headers = rows.FirstOrDefault() ?? Array.Empty<string>();
        var data = rows.Count > 1 ? rows.Skip(1).ToList() : new List<IReadOnlyList<string>>();
        return new PreviewResult
        {
            Kind = PreviewKind.Spreadsheet,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {data.Count} 行 · {item.SizeText}",
            Sheets = new[] { new SheetData { Name = "Sheet1", Headers = headers, Rows = data, TotalRows = rows.Count, Truncated = lines.Count > MaxRows } },
        };
    }

    private static List<string> SplitCsv(string line, char sep)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        foreach (char c in line)
        {
            if (c == '"') { quoted = !quoted; continue; }
            if (c == sep && !quoted) { result.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(c);
        }
        result.Add(sb.ToString());
        return result;
    }

    private static List<SheetData> ParseXlsx(ZipArchive zip)
    {
        var sheets = new List<SheetData>();
        // Shared strings
        var shared = new List<string>();
        var ss = ZipText.LoadXml(zip, "xl/sharedStrings.xml");
        if (ss is not null)
        {
            XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            foreach (var si in ss.Descendants(m + "si"))
                shared.Add(string.Concat(si.Descendants(m + "t").Select(t => t.Value)));
        }

        // Workbook sheet names
        var names = new List<string>();
        var wb = ZipText.LoadXml(zip, "xl/workbook.xml");
        if (wb is not null)
        {
            XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            foreach (var s in wb.Descendants(m + "sheet"))
                names.Add(s.Attribute("name")?.Value ?? $"Sheet{names.Count + 1}");
        }

        var sheetEntries = zip.Entries
            .Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml"))
            .OrderBy(e => e.FullName).ToList();

        for (int i = 0; i < sheetEntries.Count; i++)
        {
            using var s = sheetEntries[i].Open();
            XDocument sdoc;
            try { sdoc = XDocument.Load(s); } catch (System.Xml.XmlException) { continue; }
            XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var rows = new List<IReadOnlyList<string>>();
            int total = 0;
            foreach (var row in sdoc.Descendants(m + "row"))
            {
                total++;
                if (rows.Count >= MaxRows) continue;
                var cells = new List<string>();
                foreach (var c in row.Elements(m + "c"))
                {
                    var v = c.Element(m + "v")?.Value ?? "";
                    var t = c.Attribute("t")?.Value;
                    string value;
                    if (t == "s" && int.TryParse(v, out int idx) && idx < shared.Count) value = shared[idx];
                    else if (t == "inlineStr") value = string.Concat(c.Descendants(m + "t").Select(x => x.Value));
                    else value = v;
                    cells.Add(value ?? "");
                    if (cells.Count >= MaxCols) break;
                }
                if (cells.Count > 0) rows.Add(cells);
            }
            var headers = rows.FirstOrDefault() ?? Array.Empty<string>();
            var data = rows.Count > 1 ? rows.Skip(1).ToList() : new List<IReadOnlyList<string>>();
            sheets.Add(new SheetData
            {
                Name = i < names.Count ? names[i] : $"Sheet{i + 1}",
                Headers = headers,
                Rows = data,
                TotalRows = total,
                Truncated = total > MaxRows,
            });
        }
        return sheets;
    }

    private static SheetData ParseOds(ZipArchive zip)
    {
        var doc = ZipText.LoadXml(zip, "content.xml");
        var rows = new List<IReadOnlyList<string>>();
        if (doc is not null)
        {
            XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
            XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
            foreach (var row in doc.Descendants(table + "table-row"))
            {
                if (rows.Count >= MaxRows) break;
                var cells = new List<string>();
                foreach (var cell in row.Elements(table + "table-cell"))
                {
                    var txt = string.Concat(cell.Descendants(text + "p").Select(p => p.Value));
                    cells.Add(txt);
                    if (cells.Count >= MaxCols) break;
                }
                if (cells.Count > 0) rows.Add(cells);
            }
        }
        var headers = rows.FirstOrDefault() ?? Array.Empty<string>();
        var data = rows.Count > 1 ? rows.Skip(1).ToList() : new List<IReadOnlyList<string>>();
        return new SheetData { Name = "Sheet1", Headers = headers, Rows = data, TotalRows = rows.Count, Truncated = false };
    }
}

/// <summary>PPTX / ODP: extract slide text in order.</summary>
internal sealed class PresentationPreviewer : IPreviewer
{
    private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
    { ".pptx", ".pptm", ".ppsx", ".ppsm", ".potx", ".odp", ".otp" };

    public bool CanHandle(FileItem item) => Exts.Contains(item.Extension);

    public Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var blocks = new List<DocBlock>();
        using var zip = ZipFile.OpenRead(item.FullPath);

        if (item.Extension.StartsWith(".od", StringComparison.OrdinalIgnoreCase))
        {
            var content = ZipText.LoadXml(zip, "content.xml");
            if (content is not null)
            {
                XNamespace draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
                XNamespace text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
                int page = 0;
                foreach (var p in content.Descendants(draw + "page"))
                {
                    page++;
                    blocks.Add(new DocBlock("Heading", $"第 {page} 页"));
                    foreach (var para in p.Descendants(text + "p"))
                    {
                        var v = para.Value.Trim();
                        if (!string.IsNullOrEmpty(v)) blocks.Add(new DocBlock("Body", v));
                    }
                }
            }
        }
        else
        {
            var slideEntries = zip.Entries
                .Where(e => e.FullName.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml"))
                .OrderBy(e => NaturalKey(e.FullName)).ToList();
            int page = 0;
            foreach (var entry in slideEntries)
            {
                page++;
                blocks.Add(new DocBlock("Heading", $"第 {page} 页"));
                using var s = entry.Open();
                XDocument sd;
                try { sd = XDocument.Load(s); } catch (System.Xml.XmlException) { continue; }
                XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";
                foreach (var t in sd.Descendants(a + "t"))
                {
                    var v = t.Value.Trim();
                    if (!string.IsNullOrEmpty(v)) blocks.Add(new DocBlock("Body", v));
                }
            }
        }

        if (blocks.Count == 0)
            return Task.FromResult(PreviewResult.Placeholder(item, "演示文稿中没有可提取的文本。"));

        return Task.FromResult(new PreviewResult
        {
            Kind = PreviewKind.Document,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {item.SizeText}",
            DocBlocks = blocks,
        });
    }

    private static string NaturalKey(string s)
    {
        var m = Regex.Match(s, @"slide(\d+)\.xml", RegexOptions.IgnoreCase);
        return m.Success ? int.Parse(m.Groups[1].Value).ToString("D6") : s;
    }
}
