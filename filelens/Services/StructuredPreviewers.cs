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

/// <summary>ZIP / TAR / GZ / BZ2 / XZ / 7Z / RAR: list entries; ZIP and TAR in managed code.</summary>
internal sealed class ArchivePreviewer : IPreviewer
{
    private static readonly HashSet<string> ZipLike = new(StringComparer.OrdinalIgnoreCase)
    { ".zip", ".jar", ".war", ".ear", ".apk", ".ipa", ".whl", ".crx", ".xpi" };

    private static readonly HashSet<string> TarLike = new(StringComparer.OrdinalIgnoreCase)
    { ".tar" };

    private static readonly HashSet<string> CompressedTar = new(StringComparer.OrdinalIgnoreCase)
    { ".tgz", ".tbz", ".tbz2", ".txz", ".tzst" };

    private static readonly HashSet<string> GzLike = new(StringComparer.OrdinalIgnoreCase) { ".gz" };
    private static readonly HashSet<string> BareStreams = new(StringComparer.OrdinalIgnoreCase) { ".bz2", ".xz", ".zst", ".lzma" };

    private static readonly HashSet<string> TarHandleable = new(StringComparer.OrdinalIgnoreCase)
    { ".rar", ".7z", ".iso", ".cab", ".lzh", ".arj", ".cpio", ".rpm", ".deb" };

    public bool CanHandle(FileItem item)
    {
        var e = item.Extension;
        if (ZipLike.Contains(e) || TarLike.Contains(e) || CompressedTar.Contains(e) ||
            GzLike.Contains(e) || BareStreams.Contains(e) || TarHandleable.Contains(e))
            return true;
        // ".tar.gz" style double extensions resolve to ".gz"
        return item.Name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ||
               item.Name.EndsWith(".tar.bz2", StringComparison.OrdinalIgnoreCase) ||
               item.Name.EndsWith(".tar.xz", StringComparison.OrdinalIgnoreCase);
    }

    public Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var name = item.Name.ToLowerInvariant();
        var ext = item.Extension.ToLowerInvariant();
        List<ArchiveEntry>? entries = null;
        string note = "";

        try
        {
            if (name.EndsWith(".tar.gz", StringComparison.Ordinal) || ext == ".tgz" || ext == ".gz")
            {
                // A .tar.gz is a tarball; a bare .gz is a single compressed file.
                using (var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                {
                    entries = ArchiveReader.ListTar(gz);
                }

                if (entries is null)
                {
                    var single = ArchiveReader.ListGZip(item.FullPath,
                        Path.GetFileNameWithoutExtension(item.Name));
                    if (single is not null)
                    {
                        entries = single.Value.entries;
                        note = $"已解压 {FileItem.FormatSize(single.Value.size)}";
                    }
                }
            }
            else if (name.EndsWith(".tar.bz2", StringComparison.Ordinal) ||
                     name.EndsWith(".tar.xz", StringComparison.Ordinal) ||
                     ext is ".tbz" or ".tbz2" or ".txz" or ".tzst" or ".tar")
            {
                entries = ArchiveReader.ListWithTar(item.FullPath);
            }
            else if (ZipLike.Contains(ext))
            {
                entries = ArchiveReader.ListZip(item.FullPath);
            }
            else if (BareStreams.Contains(ext))
            {
                // A bare .bz2/.xz holds one compressed file, not a tar payload.
                // Decompress it so the entry shows a real size and the content
                // can be previewed like any other file.
                var decompressed = ArchiveReader.DecompressStream(item.FullPath, ext);
                if (decompressed is not null)
                {
                    entries = new List<ArchiveEntry>
                    {
                        new(Path.GetFileNameWithoutExtension(item.Name), decompressed.LongLength, false),
                    };
                    note = $"已解压 {FileItem.FormatSize(decompressed.LongLength)}";
                }
                else
                {
                    entries = new List<ArchiveEntry>
                    {
                        new(Path.GetFileNameWithoutExtension(item.Name), item.Size, false),
                    };
                    note = "已识别为单文件压缩流";
                }
            }
            else
            {
                entries = ArchiveReader.ListWithTar(item.FullPath);
            }
        }
        catch (Exception ex)
        {
            return Task.FromResult(PreviewResult.Placeholder(item, $"无法读取压缩包：{ex.Message}"));
        }

        if (entries is null || entries.Count == 0)
        {
            return Task.FromResult(PreviewResult.Placeholder(item,
                item.Type.Label is "压缩包"
                    ? "无法从该压缩包中读取条目列表。"
                    : "无法解析该文件的内容。"));
        }

        var subtitle = $"{item.Type.Label} · {entries.Count} 个条目";
        if (note.Length > 0) subtitle += " · " + note;
        subtitle += $" · {item.SizeText}";

        return Task.FromResult(new PreviewResult
        {
            Kind = PreviewKind.Archive,
            Title = item.Name,
            Subtitle = subtitle,
            ArchiveEntries = entries,
        });
    }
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

/// <summary>Markdown: render to HTML and show the formatted document.</summary>
internal sealed class MarkdownPreviewer : IPreviewer
{
    private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
    { ".md", ".markdown", ".mdown", ".mkd", ".mkdn", ".mdx", ".rmd", ".qmd" };

    public bool CanHandle(FileItem item) => Exts.Contains(item.Extension);

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        var source = await ZipText.ReadTextAsync(item.FullPath, ct, 4 * 1024 * 1024);
        var html = MarkdownRenderer.ToHtml(source, item.Name);

        int words = source.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

        return new PreviewResult
        {
            Kind = PreviewKind.WebView,
            Title = item.Name,
            Subtitle = $"Markdown · 已排版 · {words:N0} 词 · {item.SizeText}",
            WebViewHtml = html,
            MediaPath = item.FullPath,
        };
    }
}

/// <summary>RTF: strip control words and decode escaped characters into readable text.</summary>
internal sealed class RtfPreviewer : IPreviewer
{
    public bool CanHandle(FileItem item) => item.Extension.Equals(".rtf", StringComparison.OrdinalIgnoreCase);

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        var raw = await ZipText.ReadTextAsync(item.FullPath, ct, 4 * 1024 * 1024);
        var text = StripRtf(raw);
        if (string.IsNullOrWhiteSpace(text))
            return PreviewResult.Placeholder(item, "RTF 文档中没有可提取的文本。");

        return new PreviewResult
        {
            Kind = PreviewKind.Document,
            Title = item.Name,
            Subtitle = $"RTF 文档 · {text.Length:N0} 字符 · {item.SizeText}",
            DocBlocks = new[] { new DocBlock("Body", text) },
        };
    }

    /// <summary>
    /// Walks the RTF control stream: handles \par, \line, \tab, \uN unicode
    /// escapes, \'hh hex bytes, and skips ignorable destinations like \fonttbl.
    /// </summary>
    private static string StripRtf(string rtf)
    {
        var sb = new StringBuilder();
        var groupStack = new Stack<int>();
        int ignorableDepth = -1;
        int depth = 0;
        int i = 0;
        var pendingBytes = new List<byte>();

        void FlushBytes()
        {
            if (pendingBytes.Count == 0) return;
            try
            {
                var s = Encoding.GetEncoding(1252).GetString(pendingBytes.ToArray());
                sb.Append(s);
            }
            catch { }
            pendingBytes.Clear();
        }

        while (i < rtf.Length)
        {
            char c = rtf[i];
            switch (c)
            {
                case '{':
                    depth++;
                    groupStack.Push(depth);
                    i++;
                    continue;
                case '}':
                    FlushBytes();
                    if (groupStack.Count > 0) groupStack.Pop();
                    if (ignorableDepth >= 0 && depth <= ignorableDepth) ignorableDepth = -1;
                    depth--;
                    i++;
                    continue;
                case '\\':
                    {
                        if (i + 1 >= rtf.Length) { i++; continue; }
                        char n = rtf[i + 1];

                        if (n == '\\' || n == '{' || n == '}')
                        {
                            FlushBytes(); sb.Append(n); i += 2; continue;
                        }
                        if (n == '\'')
                        {
                            if (i + 3 < rtf.Length &&
                                byte.TryParse(rtf.AsSpan(i + 2, 2), System.Globalization.NumberStyles.HexNumber,
                                              null, out byte b))
                                pendingBytes.Add(b);
                            i += 4;
                            continue;
                        }
                        if (n == '*')
                        {
                            FlushBytes();
                            ignorableDepth = depth;
                            i += 2;
                            continue;
                        }

                        // Control word
                        int j = i + 1;
                        while (j < rtf.Length && char.IsLetter(rtf[j])) j++;
                        var word = rtf.Substring(i + 1, j - i - 1);

                        // Optional numeric parameter (may be negative)
                        int numStart = j;
                        if (j < rtf.Length && (rtf[j] == '-' || char.IsDigit(rtf[j])))
                        {
                            j++;
                            while (j < rtf.Length && char.IsDigit(rtf[j])) j++;
                        }
                        int.TryParse(rtf.AsSpan(numStart, j - numStart), out int param);

                        // Trailing space is part of the control word
                        if (j < rtf.Length && rtf[j] == ' ') j++;

                        if (ignorableDepth < 0)
                        {
                            FlushBytes();
                            switch (word)
                            {
                                case "par":
                                case "line":
                                    sb.Append('\n');
                                    break;
                                case "tab":
                                    sb.Append('\t');
                                    break;
                                case "u":
                                    // \uN uses a signed 16-bit code unit; negative values wrap.
                                    int code = param < 0 ? param + 65536 : param;
                                    sb.Append((char)code);
                                    // Skip the ANSI fallback character that follows.
                                    if (j < rtf.Length && rtf[j] != '\\' && rtf[j] != '{' && rtf[j] != '}') j++;
                                    break;
                                case "emdash":
                                    sb.Append('—');
                                    break;
                                case "endash":
                                    sb.Append('–');
                                    break;
                                case "bullet":
                                    sb.Append('•');
                                    break;
                                case "lquote":
                                    sb.Append('‘');
                                    break;
                                case "rquote":
                                    sb.Append('’');
                                    break;
                                case "ldblquote":
                                    sb.Append('“');
                                    break;
                                case "rdblquote":
                                    sb.Append('”');
                                    break;
                            }
                        }
                        i = j;
                        continue;
                    }
                case '\r':
                case '\n':
                    i++;
                    continue;
                default:
                    FlushBytes();
                    if (ignorableDepth < 0) sb.Append(c);
                    i++;
                    continue;
            }
        }

        FlushBytes();
        // Collapse excessive blank lines produced by \par markers.
        var result = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\n{3,}", "\n\n");
        return result.Trim();
    }
}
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

/// <summary>3D models: parse the geometry and hand it to the WebGL viewport.</summary>
internal sealed class Model3DPreviewer : IPreviewer
{
    public bool CanHandle(FileItem item) => item.Type.Kind == FileKind.Model3D;

    public Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var ext = item.Extension.ToLowerInvariant();
        Mesh3D? mesh;
        try
        {
            mesh = MeshLoader.Load(item.FullPath, ext);
        }
        catch (Exception ex)
        {
            return Task.FromResult(PreviewResult.Placeholder(item, $"无法解析该 3D 模型：{ex.Message}"));
        }

        if (mesh is null || (mesh.Positions.Length == 0 && mesh.Paths.Count == 0))
        {
            return Task.FromResult(PreviewResult.Placeholder(item,
                $"该 {item.Type.Label} 文件使用二进制场景格式，暂不支持直接解析几何数据。可用默认应用打开查看。"));
        }

        var info = new List<InfoRow>();
        bool isPath = mesh.Paths.Count > 0;
        if (isPath)
        {
            int points = mesh.Paths.Sum(p => p.Length / 3);
            info.Add(new InfoRow("路径点", points.ToString("N0")));
            info.Add(new InfoRow("类型", "GCODE 打印/加工路径"));
        }
        else
        {
            info.Add(new InfoRow("顶点", (mesh.Positions.Length / 3).ToString("N0")));
            info.Add(new InfoRow("三角形", mesh.TriangleCount.ToString("N0")));
        }
        info.Add(new InfoRow("包围盒",
            $"{mesh.MaxX - mesh.MinX:0.##} × {mesh.MaxY - mesh.MinY:0.##} × {mesh.MaxZ - mesh.MinZ:0.##}"));
        info.Add(new InfoRow("格式", ext.TrimStart('.').ToUpperInvariant()));

        return Task.FromResult(new PreviewResult
        {
            Kind = PreviewKind.Model3D,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {item.SizeText}",
            Mesh = mesh,
            InfoRows = info,
            ModelGlyph = item.Glyph,
        });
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
