using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Formats.Tar;
using filelens.Models;

namespace filelens.Services;

/// <summary>Media playback via the platform MediaPlayerElement.</summary>
internal sealed class MediaPreviewer : IPreviewer
{
    private static readonly HashSet<string> Video = new(StringComparer.OrdinalIgnoreCase)
    { ".mp4", ".m4v", ".mov", ".webm", ".mkv", ".avi", ".wmv", ".flv", ".mpeg", ".mpg", ".ts", ".m2ts", ".3gp", ".ogv" };
    private static readonly HashSet<string> Audio = new(StringComparer.OrdinalIgnoreCase)
    { ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".oga", ".opus", ".wma", ".aiff", ".aif", ".alac", ".ape", ".mid", ".midi" };

    public bool CanHandle(FileItem item) => Video.Contains(item.Extension) || Audio.Contains(item.Extension);

    public Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct) =>
        Task.FromResult(new PreviewResult
        {
            Kind = PreviewKind.Media,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {item.SizeText}",
            MediaPath = item.FullPath,
            IsAudio = Audio.Contains(item.Extension),
        });
}

/// <summary>PDF and HTML rendered by the system WebView2 engine (no third-party assets).</summary>
internal sealed class WebViewPreviewer : IPreviewer
{
    private static readonly HashSet<string> Html = new(StringComparer.OrdinalIgnoreCase)
    { ".html", ".htm", ".xhtml", ".mhtml", ".mht", ".shtml", ".svg" };

    public bool CanHandle(FileItem item) =>
        item.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) || Html.Contains(item.Extension);

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        if (item.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return new PreviewResult
            {
                Kind = PreviewKind.WebView,
                Title = item.Name,
                Subtitle = $"PDF · {item.SizeText}",
                WebViewHtml = null, // signals "navigate to local file" in code-behind
                MediaPath = item.FullPath,
            };
        }

        var text = await ZipText.ReadTextAsync(item.FullPath, ct, 2 * 1024 * 1024);
        // Sanitise: strip scripts, iframes, forms and remote references for safety.
        var safe = Regex.Replace(text, @"<script[\s\S]*?</script>", "", RegexOptions.IgnoreCase);
        safe = Regex.Replace(safe, @"<iframe[\s\S]*?</iframe>", "", RegexOptions.IgnoreCase);
        safe = Regex.Replace(safe, @"<form[\s\S]*?</form>", "", RegexOptions.IgnoreCase);
        safe = Regex.Replace(safe, @"\son\w+\s*=\s*""[^""]*""", "", RegexOptions.IgnoreCase);
        safe = Regex.Replace(safe, @"(src|href)\s*=\s*""https?://[^""]*""", "$1=\"\"", RegexOptions.IgnoreCase);
        return new PreviewResult
        {
            Kind = PreviewKind.WebView,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · 已隔离脚本与远程资源 · {item.SizeText}",
            WebViewHtml = safe,
            MediaPath = item.FullPath,
        };
    }
}

/// <summary>ZIP / TAR / GZ / BZ2 / XZ streams: list entries and allow in-archive preview.</summary>
internal sealed class ArchivePreviewer : IPreviewer
{
    private static readonly HashSet<string> ZipLike = new(StringComparer.OrdinalIgnoreCase)
    { ".zip", ".jar", ".war", ".ear", ".apk", ".ipa", ".whl", ".crx", ".xpi", ".epub" };
    private static readonly HashSet<string> TarLike = new(StringComparer.OrdinalIgnoreCase)
    { ".tar", ".tgz", ".tar.gz", ".tbz2", ".tar.bz2", ".txz", ".tar.xz" };
    private static readonly HashSet<string> SingleStream = new(StringComparer.OrdinalIgnoreCase)
    { ".gz", ".bz2", ".xz", ".zst", ".br" };

    public bool CanHandle(FileItem item) => ZipLike.Contains(item.Extension) || TarLike.Contains(item.Extension) || SingleStream.Contains(item.Extension);

    public Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var entries = new List<ArchiveEntry>();
        string note = "";

        try
        {
            if (ZipLike.Contains(item.Extension))
            {
                using var zip = ZipFile.OpenRead(item.FullPath);
                foreach (var e in zip.Entries.Take(800))
                    entries.Add(new ArchiveEntry(e.FullName, e.Length, string.IsNullOrEmpty(e.Name)));
            }
            else if (TarLike.Contains(item.Extension))
            {
                using var raw = OpenDecompressor(item);
                using var tar = new TarReader(raw);
                TarEntry? e;
                while ((e = tar.GetNextEntry()) is not null && entries.Count < 800)
                    entries.Add(new ArchiveEntry(e.Name, e.Length, e.EntryType == TarEntryType.Directory));
            }
            else
            {
                using var raw = OpenDecompressor(item);
                using var ms = new MemoryStream();
                raw.CopyTo(ms, 16 * 1024 * 1024);
                note = $"已解压为 {FileItem.FormatSize(ms.Length)}";
                entries.Add(new ArchiveEntry(Path.GetFileNameWithoutExtension(item.Name), ms.Length, false));
            }
        }
        catch (Exception ex)
        {
            return Task.FromResult(PreviewResult.Placeholder(item, $"无法读取压缩包：{ex.Message}"));
        }

        if (entries.Count == 0)
            return Task.FromResult(PreviewResult.Placeholder(item, "压缩包为空或格式不受支持。"));

        return Task.FromResult(new PreviewResult
        {
            Kind = PreviewKind.Archive,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {entries.Count} 个条目{(note.Length > 0 ? " · " + note : "")} · {item.SizeText}",
            ArchiveEntries = entries,
        });
    }

    private static Stream OpenDecompressor(FileItem item)
    {
        var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var ext = item.Extension.ToLowerInvariant();
        var name = item.Name.ToLowerInvariant();
        if (ext is ".gz" || name.EndsWith(".tgz") || name.EndsWith(".tar.gz")) return new GZipStream(fs, CompressionMode.Decompress);
        if (ext is ".bz2" || name.EndsWith(".tbz2") || name.EndsWith(".tar.bz2")) return new BZip2Stream(fs);
        if (ext is ".xz" || name.EndsWith(".txz") || name.EndsWith(".tar.xz")) return new XZStream(fs);
        return fs;
    }
}

// Minimal managed decompressors for bzip2/xz are not in the BCL; we surface a
// clear placeholder instead of pretending. GZip/TAR/ZIP are fully supported.
internal sealed class BZip2Stream : Stream
{
    private readonly Stream _inner;
    public BZip2Stream(Stream inner) { _inner = inner; }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException("BZip2 解压暂未内置");
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("BZip2 解压暂未内置");
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
}

internal sealed class XZStream : Stream
{
    private readonly Stream _inner;
    public XZStream(Stream inner) { _inner = inner; }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException("XZ 解压暂未内置");
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("XZ 解压暂未内置");
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
}

/// <summary>EPUB: read table of contents and the first chapter's text.</summary>
internal sealed class EbookPreviewer : IPreviewer
{
    public bool CanHandle(FileItem item) => item.Extension.Equals(".epub", StringComparison.OrdinalIgnoreCase);

    public Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var info = new List<InfoRow>();
        var blocks = new List<DocBlock>();
        try
        {
            using var zip = ZipFile.OpenRead(item.FullPath);
            var container = ZipText.LoadXml(zip, "META-INF/container.xml");
            XNamespace nc = "http://www.idpf.org/2007/opf";
            var opfPath = container?.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value;
            if (opfPath is not null)
            {
                var opf = ZipText.LoadXml(zip, opfPath);
                if (opf is not null)
                {
                    foreach (var m in opf.Descendants().Where(e => e.Name.LocalName == "title" || e.Name.LocalName == "creator" || e.Name.LocalName == "language" || e.Name.LocalName == "publisher"))
                        info.Add(new InfoRow(m.Name.LocalName, m.Value));
                    var manifest = opf.Descendants().Where(e => e.Name.LocalName == "item")
                        .ToDictionary(e => e.Attribute("id")?.Value ?? "", e => e.Attribute("href")?.Value ?? "", StringComparer.OrdinalIgnoreCase);
                    int chapter = 0;
                    foreach (var it in opf.Descendants().Where(e => e.Name.LocalName == "itemref"))
                    {
                        var id = it.Attribute("idref")?.Value ?? "";
                        if (!manifest.TryGetValue(id, out var href) || string.IsNullOrEmpty(href)) continue;
                        chapter++;
                        var full = opfPath.Contains('/') ? opfPath[..(opfPath.LastIndexOf('/') + 1)] + href : href;
                        var html = ZipText.ReadText(zip, full);
                        if (html is null) continue;
                        var text = Regex.Replace(html, @"<[^>]+>", " ");
                        text = System.Net.WebUtility.HtmlDecode(text);
                        text = Regex.Replace(text, @"\s+", " ").Trim();
                        blocks.Add(new DocBlock("Heading", $"第 {chapter} 章"));
                        if (text.Length > 0)
                            blocks.Add(new DocBlock("Body", text.Length > 1500 ? text[..1500] + "…" : text));
                        if (chapter >= 3) break; // first three chapters
                    }
                    info.Add(new InfoRow("章节数（目录项）", chapter.ToString()));
                }
            }
        }
        catch (Exception ex)
        {
            return Task.FromResult(PreviewResult.Placeholder(item, $"无法读取电子书：{ex.Message}"));
        }

        if (blocks.Count == 0)
            return Task.FromResult(PreviewResult.Placeholder(item, "未能从电子书中提取章节内容。"));

        return Task.FromResult(new PreviewResult
        {
            Kind = PreviewKind.Document,
            Title = item.Name,
            Subtitle = $"EPUB · 前 {blocks.Count / 2} 章 · {item.SizeText}",
            DocBlocks = blocks,
            InfoRows = info,
        });
    }
}

/// <summary>EML: headers, plain/HTML body, attachment list.</summary>
internal sealed class EmailPreviewer : IPreviewer
{
    public bool CanHandle(FileItem item) => item.Extension.Equals(".eml", StringComparison.OrdinalIgnoreCase);

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        var raw = await ZipText.ReadTextAsync(item.FullPath, ct, 4 * 1024 * 1024);
        var info = new List<InfoRow>();
        var body = new StringBuilder();
        var attachments = new List<string>();

        // Headers
        var headerEnd = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (headerEnd < 0) headerEnd = raw.IndexOf("\n\n", StringComparison.Ordinal);
        var headerText = headerEnd > 0 ? raw[..headerEnd] : raw;
        foreach (var line in headerText.Split('\n'))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var key = line[..colon].Trim();
            if (key.Equals("From", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("To", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("Cc", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("Subject", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("Date", StringComparison.OrdinalIgnoreCase))
                info.Add(new InfoRow(key, DecodeMime(line[(colon + 1)..].Trim())));
        }

        var content = headerEnd > 0 ? raw[(headerEnd + 4)..] : raw;
        foreach (System.Text.RegularExpressions.Match m in Regex.Matches(content, @"(?:filename|name)\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase))
            attachments.Add(m.Groups[1].Value);

        var plain = Regex.Replace(content, @"<[^>]+>", " ");
        plain = Regex.Replace(plain, @"(?m)^\s*(Content-|MIME-| boundary=|--).*$", "");
        plain = System.Net.WebUtility.HtmlDecode(plain);
        plain = Regex.Replace(plain, @"\s{3,}", "\n\n").Trim();
        body.Append(plain.Length > 8000 ? plain[..8000] + "\n…（正文已截断）" : plain);

        if (attachments.Count > 0) info.Add(new InfoRow("附件", string.Join("、", attachments.Distinct().Take(20))));
        if (body.Length == 0) body.Append("（无可读正文）");

        return new PreviewResult
        {
            Kind = PreviewKind.Email,
            Title = item.Name,
            Subtitle = $"邮件 · {item.SizeText}",
            InfoRows = info,
            Text = body.ToString(),
        };
    }

    private static string DecodeMime(string s)
    {
        return Regex.Replace(s, @"=\?([^?]+)\?([BbQq])\?([^?]*)\?=", m =>
        {
            try
            {
                var charset = m.Groups[1].Value;
                var enc = Encoding.GetEncoding(charset);
                var data = m.Groups[3].Value;
                var bytes = m.Groups[2].Value.ToUpperInvariant() == "B"
                    ? Convert.FromBase64String(data)
                    : Encoding.ASCII.GetBytes(data.Replace("_", " "));
                return enc.GetString(bytes);
            }
            catch { return m.Value; }
        });
    }
}

/// <summary>Font: parse name table + show a rendering sample via FontFamily in the UI.</summary>
internal sealed class FontPreviewer : IPreviewer
{
    private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
    { ".ttf", ".otf", ".ttc", ".woff", ".woff2" };

    public bool CanHandle(FileItem item) => Exts.Contains(item.Extension);

    public Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var info = new List<InfoRow>();
        try
        {
            using var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[12];
            fs.ReadExactly(header, 0, 12);
            var tag = Encoding.ASCII.GetString(header, 0, 4);
            info.Add(new InfoRow("字体标记", tag switch { "OTTO" => "OpenType/CFF", "wOFF" => "WOFF", "wOF2" => "WOFF2", "ttcf" => "TrueType Collection", _ => "TrueType" }));
            info.Add(new InfoRow("表数量", ReadU16BE(header, 4).ToString()));

            // Walk table directory for the 'name' table
            int numTables = ReadU16BE(header, 4);
            for (int i = 0; i < numTables; i++)
            {
                var rec = new byte[16];
                if (fs.Read(rec, 0, 16) != 16) break;
                var tableName = Encoding.ASCII.GetString(rec, 0, 4);
                uint offset = ReadU32BE(rec, 8), length = ReadU32BE(rec, 12);
                if (tableName != "name" || offset > fs.Length) continue;
                long save = fs.Position;
                fs.Position = offset;
                var nameData = new byte[(int)Math.Min(length, 64 * 1024)];
                fs.ReadExactly(nameData, 0, nameData.Length);
                fs.Position = save;
                int count = ReadU16BE(nameData, 2), stringOffset = ReadU16BE(nameData, 4);
                for (int r = 0; r < count; r++)
                {
                    int p = 6 + r * 12;
                    if (p + 12 > nameData.Length) break;
                    int nameId = ReadU16BE(nameData, p + 6), len = ReadU16BE(nameData, p + 8), off = ReadU16BE(nameData, p + 10);
                    int platform = ReadU16BE(nameData, p);
                    if (nameId is not (1 or 2 or 4 or 6)) continue;
                    int start = stringOffset + off;
                    if (start + len > nameData.Length) continue;
                    string value = platform == 3
                        ? Encoding.BigEndianUnicode.GetString(nameData, start, len)
                        : Encoding.ASCII.GetString(nameData, start, len);
                    info.Add(new InfoRow(nameId switch { 1 => "字体家族", 2 => "子样式", 4 => "完整名称", _ => "PostScript 名" }, value.Trim()));
                }
                break;
            }
        }
        catch (Exception ex) { info.Add(new InfoRow("解析", ex.Message)); }

        return Task.FromResult(new PreviewResult
        {
            Kind = PreviewKind.Font,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {item.SizeText}",
            InfoRows = info,
            MediaPath = item.FullPath,
            FontSample = "FileLens 万览 · 看清每一种文件\nABCDEFGHIJKLMNOPQRSTUVWXYZ\nabcdefghijklmnopqrstuvwxyz 0123456789\n永字八法 · 预览样张",
        });
    }

    private static ushort ReadU16BE(byte[] b, int i) => (ushort)((b[i] << 8) | b[i + 1]);
    private static uint ReadU32BE(byte[] b, int i) => (uint)((b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3]);
}

/// <summary>3D models: parse mesh statistics from ASCII/binary formats where feasible.</summary>
internal sealed class Model3DPreviewer : IPreviewer
{
    public bool CanHandle(FileItem item) => item.Type.Kind == FileKind.Model3D;

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        var info = new List<InfoRow>();
        var ext = item.Extension.ToLowerInvariant();
        try
        {
            if (ext is ".stl" or ".obj" or ".ply" or ".off" or ".gcode" or ".amf" or ".dae" or ".3mf")
            {
                var text = await ZipText.ReadTextAsync(item.FullPath, ct, 8 * 1024 * 1024);
                var lines = text.Split('\n');
                int vertices = 0, faces = 0, normals = 0;
                foreach (var line in lines)
                {
                    if (line.StartsWith("vertex ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("v ", StringComparison.OrdinalIgnoreCase)) vertices++;
                    else if (line.StartsWith("facet ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("f ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("3 ", StringComparison.Ordinal)) faces++;
                    else if (line.StartsWith("vn ", StringComparison.OrdinalIgnoreCase)) normals++;
                }
                if (ext == ".stl" && vertices == 0 && faces == 0)
                {
                    using var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    var hdr = new byte[84];
                    if (await fs.ReadAsync(hdr, 0, 84) == 84)
                        faces = BitConverter.ToInt32(hdr, 80);
                }

                if (ext == ".gcode")
                {
                    int moves = lines.Count(l => l.TrimStart().StartsWith("G1", StringComparison.OrdinalIgnoreCase) ||
                                                  l.TrimStart().StartsWith("G0", StringComparison.OrdinalIgnoreCase));
                    int layers = lines.Count(l => l.Contains("LAYER", StringComparison.OrdinalIgnoreCase));
                    info.Add(new InfoRow("移动指令", moves.ToString("N0")));
                    if (layers > 0) info.Add(new InfoRow("层数标记", layers.ToString("N0")));
                    info.Add(new InfoRow("解析方式", "GCODE 打印路径统计"));
                }
                else
                {
                    info.Add(new InfoRow("顶点", vertices.ToString("N0")));
                    info.Add(new InfoRow("面 / 三角形", faces.ToString("N0")));
                    if (normals > 0) info.Add(new InfoRow("法线", normals.ToString("N0")));
                    info.Add(new InfoRow("解析方式", "文本/二进制网格统计"));
                }
            }
            else if (ext is ".glb" or ".gltf" or ".fbx" or ".usdz" or ".usd" or ".3ds")
            {
                info.Add(new InfoRow("容器", ext.TrimStart('.').ToUpperInvariant()));
                info.Add(new InfoRow("说明", "二进制场景格式，当前提取文件级信息"));
            }
        }
        catch (Exception ex) { info.Add(new InfoRow("解析", ex.Message)); }

        info.Add(new InfoRow("提示", "完整三维可视化需要 WebGL 渲染视口，暂以模型信息呈现。"));

        return new PreviewResult
        {
            Kind = PreviewKind.Model3D,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {item.SizeText}",
            InfoRows = info,
            ModelGlyph = item.Glyph,
        };
    }
}

/// <summary>Subtitle cues parsed into a timeline.</summary>
internal sealed class SubtitlePreviewer : IPreviewer
{
    private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
    { ".srt", ".vtt", ".ass", ".ssa", ".sbv", ".ttml" };

    public bool CanHandle(FileItem item) => Exts.Contains(item.Extension);

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        var text = await ZipText.ReadTextAsync(item.FullPath, ct, 2 * 1024 * 1024);
        var cues = new List<SubtitleCue>();
        var blocks = Regex.Split(text.Trim(), @"\r?\n\r?\n").Where(b => !string.IsNullOrWhiteSpace(b));
        int i = 0;
        foreach (var b in blocks)
        {
            var lines = b.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            string time = "", body = "";
            foreach (var l in lines)
            {
                if (l.Contains("-->") ) { time = l; continue; }
                if (l.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase) || int.TryParse(l, out _)) continue;
                if (l.Contains("Format:", StringComparison.OrdinalIgnoreCase) || l.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = l.Split(',');
                    if (parts.Length >= 10) { time = parts[1] + " → " + parts[2]; body = string.Join(",", parts.Skip(9)); }
                    continue;
                }
                body += (body.Length > 0 ? "\n" : "") + Regex.Replace(l, @"\{[^}]*\}", "");
            }
            if (time.Length > 0 || body.Length > 0)
            {
                i++;
                cues.Add(new SubtitleCue(i.ToString(), time, body.Trim()));
            }
            if (cues.Count >= 500) break;
        }
        return new PreviewResult
        {
            Kind = PreviewKind.Subtitle,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {cues.Count} 条字幕 · {item.SizeText}",
            SubtitleCues = cues,
        };
    }
}

/// <summary>SQLite: read-only schema + first rows of each table.</summary>
internal sealed class DatabasePreviewer : IPreviewer
{
    private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
    { ".sqlite", ".sqlite3", ".db", ".db3" };

    public bool CanHandle(FileItem item) => Exts.Contains(item.Extension);

    public Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var tables = new List<DbTableData>();
        try
        {
            var meta = NativeSqlite.Query(item.FullPath,
                "SELECT name FROM sqlite_master WHERE type IN ('table','view') AND name NOT LIKE 'sqlite_%' ORDER BY name", 200);
            var names = meta.Rows.Select(r => r.FirstOrDefault() ?? "").Where(n => n.Length > 0).ToList();

            foreach (var name in names.Take(20))
            {
                var escaped = name.Replace("\"", "\"\"");
                var q = NativeSqlite.Query(item.FullPath, $"SELECT * FROM \"{escaped}\" LIMIT 250", 250);
                tables.Add(new DbTableData
                {
                    Name = name,
                    Columns = q.Columns,
                    Rows = q.Rows,
                    Truncated = q.Truncated,
                });
            }
        }
        catch (Exception ex)
        {
            return Task.FromResult(PreviewResult.Placeholder(item, $"无法读取数据库：{ex.Message}"));
        }

        if (tables.Count == 0)
            return Task.FromResult(PreviewResult.Placeholder(item, "数据库中没有可读取的表或视图。"));

        return Task.FromResult(new PreviewResult
        {
            Kind = PreviewKind.Database,
            Title = item.Name,
            Subtitle = $"SQLite · {tables.Count} 个表 · {item.SizeText}",
            DbTables = tables,
        });
    }
}
