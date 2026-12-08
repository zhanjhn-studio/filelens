using System.Text;
using System.Text.Json;
using filelens.Models;

namespace filelens.Services;

public interface IPreviewer
{
    bool CanHandle(FileItem item);
    Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct);
}

/// <summary>
/// Routes a file to the most specific renderer. The order matters: concrete
/// formats first, generic text next, hex last as an honest catch-all.
/// </summary>
public sealed class PreviewService
{
    private readonly IReadOnlyList<IPreviewer> _previewers;

    public PreviewService()
    {
        _previewers = new IPreviewer[]
        {
            new MediaPreviewer(),        // video / audio
            new WebViewPreviewer(),      // PDF / HTML
            new SpreadsheetPreviewer(),  // xlsx / ods / csv
            new WordPreviewer(),         // docx / odt
            new RtfPreviewer(),          // rtf
            new MarkdownPreviewer(),     // md -> rendered HTML
            new PresentationPreviewer(),// pptx / odp
            new EbookPreviewer(),        // epub (before generic ZIP)
            new EmailPreviewer(),        // eml
            new FontPreviewer(),         // ttf / otf / woff
            new DatabasePreviewer(),     // sqlite
            new SubtitlePreviewer(),     // srt / vtt / ass
            new Model3DPreviewer(),      // 3D mesh stats
            new ArchivePreviewer(),      // zip / tar / gz
            new ImagePreviewer(),        // native WIC images
            new JsonPreviewer(),         // json
            new TextPreviewer(),         // text / code / markdown
            new HexPreviewer(),          // everything else
        };
    }

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct = default)
    {
        if (item.IsDirectory)
            return PreviewResult.Placeholder(item, "文件夹没有内容预览。双击或在列表中打开它即可浏览。");

        var handler = _previewers.FirstOrDefault(p => p.CanHandle(item));
        if (handler is null) return PreviewResult.Placeholder(item, "无法识别该文件类型。");

        try
        {
            return await handler.PreviewAsync(item, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return PreviewResult.Placeholder(item, $"预览失败：{ex.Message}");
        }
    }
}

internal sealed class ImagePreviewer : IPreviewer
{
    private static readonly HashSet<string> Native = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".apng", ".gif", ".webp", ".bmp",
        ".ico", ".tif", ".tiff", ".svg", ".avif", ".jxl", ".heic", ".heif", ".psd", ".dds"
    };

    public bool CanHandle(FileItem item) => Native.Contains(item.Extension);

    public Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct) =>
        Task.FromResult(new PreviewResult
        {
            Kind = PreviewKind.Image,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {item.SizeText}",
            ImagePath = item.FullPath,
        });
}

internal sealed class JsonPreviewer : IPreviewer
{
    private static readonly HashSet<string> Exts = new(StringComparer.OrdinalIgnoreCase)
    { ".json", ".json5", ".jsonc", ".geojson" };

    public bool CanHandle(FileItem item) => Exts.Contains(item.Extension);

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        var text = await ReadTextAsync(item, ct);
        string formatted = text;
        try
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            formatted = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException) { /* keep raw text when it isn't valid JSON */ }

        return new PreviewResult
        {
            Kind = PreviewKind.Json,
            Title = item.Name,
            Subtitle = $"JSON · {item.SizeText}",
            Text = formatted,
            Language = "json",
        };
    }

    internal static async Task<string> ReadTextAsync(FileItem item, CancellationToken ct)
    {
        await using var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(fs, DetectEncoding(fs), detectEncodingFromByteOrderMarks: true);
        var sb = new StringBuilder();
        var buffer = new char[8192];
        int total = 0;
        while (total < 2 * 1024 * 1024)
        {
            int n = await reader.ReadAsync(buffer, 0, buffer.Length);
            if (n == 0) break;
            ct.ThrowIfCancellationRequested();
            sb.Append(buffer, 0, n);
            total += n;
        }
        return sb.ToString();
    }

    private static Encoding DetectEncoding(FileStream fs)
    {
        var bom = new byte[4];
        int read = fs.Read(bom, 0, 4);
        fs.Position = 0;
        if (read >= 3 && bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF) return Encoding.UTF8;
        if (read >= 2 && bom[0] == 0xFF && bom[1] == 0xFE) return Encoding.Unicode;
        if (read >= 2 && bom[0] == 0xFE && bom[1] == 0xFF) return Encoding.BigEndianUnicode;
        return Encoding.UTF8;
    }
}

internal sealed class TextPreviewer : IPreviewer
{
    private static readonly HashSet<string> TextExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".text", ".log", ".nfo", ".md", ".markdown", ".mdown", ".mkd", ".rmd",
        ".xml", ".yaml", ".yml", ".toml", ".ini", ".cfg", ".conf", ".properties", ".env",
        ".sql", ".css", ".scss", ".sass", ".less", ".cs", ".js", ".mjs", ".cjs",
        ".ts", ".tsx", ".jsx", ".py", ".pyw", ".java", ".kt", ".c", ".h", ".cpp", ".hpp",
        ".rs", ".go", ".rb", ".php", ".swift", ".sh", ".bash", ".ps1", ".bat", ".cmd",
        ".lua", ".r", ".vue", ".svelte", ".gradle", ".cmake", ".proto", ".graphql",
        ".gitignore", ".gitattributes", ".editorconfig", ".asm", ".v", ".sv", ".tf", ".hcl",
        ".jsonl", ".ndjson", ".ipynb", ".makefile", ".dockerfile", ".readme", ".me",
        ".mtl", ".csv-note", ".sub", ".cue", ".tcl", ".awk", ".sed", ".diff", ".patch",
        ".doc", ".wps", ".ppt", ".pps", ".xls", ".pages", ".numbers", ".key",
        ".fb2", ".tex", ".bib", ".rst", ".adoc", ".org",
    };

    public bool CanHandle(FileItem item) =>
        TextExts.Contains(item.Extension) ||
        (string.IsNullOrEmpty(item.Extension) && item.Size < 1024 * 1024) ||
        item.Type.Kind is FileKind.Text or FileKind.Code or FileKind.Markdown;

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        var text = await JsonPreviewer.ReadTextAsync(item, ct);
        var kind = item.Extension is ".md" or ".markdown" or ".rtf" or ".tex"
            ? PreviewKind.Text : PreviewKind.Code;
        return new PreviewResult
        {
            Kind = kind,
            Title = item.Name,
            Subtitle = $"{item.Type.Label} · {item.SizeText} · {CountLines(text):N0} 行",
            Text = text,
            Language = item.Extension.TrimStart('.').ToLowerInvariant(),
        };
    }

    private static int CountLines(string s) => s.Length == 0 ? 0 : s.Count(c => c == '\n') + 1;
}

/// <summary>Last-resort preview: hex + ASCII of the first 64 KB.</summary>
internal sealed class HexPreviewer : IPreviewer
{
    public bool CanHandle(FileItem item) => true;

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        const int max = 64 * 1024;
        var lines = new List<HexLine>();
        await using var fs = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[Math.Min(max, (int)Math.Min(fs.Length, max))];
        int read = await fs.ReadAsync(buffer, 0, buffer.Length);
        ct.ThrowIfCancellationRequested();

        for (int offset = 0; offset < read; offset += 16)
        {
            int len = Math.Min(16, read - offset);
            var hex = new StringBuilder(48);
            var ascii = new StringBuilder(16);
            for (int i = 0; i < 16; i++)
            {
                if (i == 8) hex.Append(' ');
                if (i < len)
                {
                    byte b = buffer[offset + i];
                    hex.Append(b.ToString("X2")).Append(' ');
                    ascii.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
                }
                else { hex.Append("   "); }
            }
            lines.Add(new HexLine($"{(long)offset:X8}", hex.ToString().TrimEnd(), ascii.ToString()));
        }

        return new PreviewResult
        {
            Kind = PreviewKind.Hex,
            Title = item.Name,
            Subtitle = $"二进制 · 前 {FileItem.FormatSize(read)}（共 {item.SizeText}）",
            HexLines = lines,
        };
    }
}
