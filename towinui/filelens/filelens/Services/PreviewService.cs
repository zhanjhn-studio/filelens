using System.Text;
using System.Text.Json;
using filelens.Models;

namespace filelens.Services;

public enum PreviewKind { Empty, Image, Text, Code, Json, Hex, Placeholder }

public sealed class PreviewResult
{
    public PreviewKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";

    public string? ImagePath { get; init; }
    public string? Text { get; init; }
    public string? Language { get; init; }
    public IReadOnlyList<HexLine>? HexLines { get; init; }
    public string? Message { get; init; }
    public string? Glyph { get; init; }

    /// <summary>
    /// Shown when nothing is selected. Keeping a non-null result matters here:
    /// x:Bind does not update its target when a path segment is null, which
    /// would leave every preview section at its default Visible state.
    /// </summary>
    public static PreviewResult Empty() => new()
    {
        Kind = PreviewKind.Empty,
        Title = "未选择文件",
        Subtitle = "从左侧列表挑一个文件",
    };

    public static PreviewResult Placeholder(FileItem item, string message) => new()
    {
        Kind = PreviewKind.Placeholder,
        Title = item.Name,
        Subtitle = item.Type.Label,
        Glyph = item.Glyph,
        Message = message,
    };
}

public sealed record HexLine(string Offset, string Hex, string Ascii);

public interface IPreviewer
{
    bool CanHandle(FileItem item);
    Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct);
}

/// <summary>
/// Resolves a file to a native preview. Formats with no native renderer yet
/// produce an honest "recognized, not rendered yet" placeholder — the hook
/// where a WebView2-backed renderer (reusing the original JS engines) can be
/// plugged in later without touching the UI.
/// </summary>
public sealed class PreviewService
{
    private readonly IReadOnlyList<IPreviewer> _previewers;

    public PreviewService()
    {
        _previewers = new IPreviewer[]
        {
            new ImagePreviewer(),
            new JsonPreviewer(),
            new TextPreviewer(),
            new HexPreviewer(),
        };
    }

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct = default)
    {
        if (item.IsDirectory)
            return PreviewResult.Placeholder(item, "文件夹没有内容预览。双击或在列表中打开它即可浏览。");

        var handler = _previewers.FirstOrDefault(p => p.CanHandle(item));
        if (handler is not null)
        {
            try { return await handler.PreviewAsync(item, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                return PreviewResult.Placeholder(item, $"预览失败：{ex.Message}");
            }
        }

        return PreviewResult.Placeholder(item, BuildPlaceholderMessage(item));
    }

    private static string BuildPlaceholderMessage(FileItem item)
    {
        var label = item.Type.Label;
        return item.Type.Kind switch
        {
            FileKind.Video or FileKind.Audio =>
                $"{label}预览尚未移植到 WinUI 版本。视频/音频需要媒体播放引擎，将在后续版本接入。",
            FileKind.Model3D =>
                $"{label}预览尚未移植。3D 渲染需要 WebGL / Three.js，计划通过 WebView2 复用原有引擎。",
            FileKind.Pdf or FileKind.Word or FileKind.Excel or FileKind.PowerPoint or FileKind.Ebook =>
                $"{label}预览尚未移植。文档渲染引擎（pdf.js / SheetJS / docx-preview）计划通过 WebView2 复用。",
            FileKind.Archive or FileKind.Database or FileKind.Email or FileKind.Font =>
                $"{label}预览尚未移植到 WinUI 版本，当前仅显示文件信息。",
            FileKind.Recognized =>
                "此格式已被识别，但暂不渲染。",
            _ =>
                $"暂不支持预览 {label}，你可以用默认应用打开或查看文件详情。",
        };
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
        // Cap preview at 2 MB so a huge log never freezes the UI.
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
        ".csv", ".tsv", ".srt", ".vtt", ".ass", ".ssa", ".sbv", ".ttml", ".html", ".htm",
        ".xhtml", ".sql", ".css", ".scss", ".sass", ".less", ".cs", ".js", ".mjs", ".cjs",
        ".ts", ".tsx", ".jsx", ".py", ".pyw", ".java", ".kt", ".c", ".h", ".cpp", ".hpp",
        ".rs", ".go", ".rb", ".php", ".swift", ".sh", ".bash", ".ps1", ".bat", ".cmd",
        ".lua", ".r", ".vue", ".svelte", ".gradle", ".cmake", ".proto", ".graphql",
        ".gitignore", ".gitattributes", ".editorconfig", ".asm", ".v", ".sv", ".tf", ".hcl",
        ".jsonl", ".ndjson", ".ipynb", ".makefile", ".dockerfile", ".readme", ".me",
        ".mtl", ".obj", ".csv-note", ".sub", ".cue", ".tcl", ".awk", ".sed", ".diff", ".patch",
    };

    public bool CanHandle(FileItem item) =>
        TextExts.Contains(item.Extension) ||
        (string.IsNullOrEmpty(item.Extension) && item.Size < 1024 * 1024) ||
        item.Type.Kind is FileKind.Text or FileKind.Code or FileKind.Markdown or FileKind.Subtitle;

    public async Task<PreviewResult> PreviewAsync(FileItem item, CancellationToken ct)
    {
        var text = await JsonPreviewer.ReadTextAsync(item, ct);
        var kind = item.Extension.Equals(".md", StringComparison.OrdinalIgnoreCase) ||
                   item.Extension.Equals(".markdown", StringComparison.OrdinalIgnoreCase)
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
