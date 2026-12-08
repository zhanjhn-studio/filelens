using System.Collections.ObjectModel;

namespace filelens.Models;

/// <summary>Which renderer the preview surface should show.</summary>
public enum PreviewKind
{
    Empty,
    Image,
    Text,
    Code,
    Json,
    Hex,
    Media,
    WebView,
    Document,
    Spreadsheet,
    Archive,
    Model3D,
    Font,
    Email,
    Database,
    Subtitle,
    Placeholder,
}

/// <summary>A single paragraph / line in a rich document preview.</summary>
public sealed record DocBlock(string Style, string Text);

/// <summary>A parsed worksheet: header + rows, kept as strings for simple binding.</summary>
public sealed class SheetData
{
    public string Name { get; init; } = "";
    public IReadOnlyList<string> Headers { get; init; } = Array.Empty<string>();
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = Array.Empty<IReadOnlyList<string>>();
    public int TotalRows { get; init; }
    public bool Truncated { get; init; }
}

/// <summary>An entry inside an archive.</summary>
public sealed record ArchiveEntry(string Path, long Size, bool IsDirectory);

/// <summary>A row/column pair shown in structured metadata views.</summary>
public sealed record InfoRow(string Label, string Value);

/// <summary>A cue in a subtitle file.</summary>
public sealed record SubtitleCue(string Index, string Time, string Text);

/// <summary>A table in a SQLite database preview.</summary>
public sealed class DbTableData
{
    public string Name { get; init; } = "";
    public IReadOnlyList<string> Columns { get; init; } = Array.Empty<string>();
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = Array.Empty<IReadOnlyList<string>>();
    public bool Truncated { get; init; }
}

/// <summary>Result of any previewer. Only the fields relevant to Kind are set.</summary>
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

    // Media / WebView
    public string? MediaPath { get; init; }
    public bool IsAudio { get; init; }
    public string? WebViewHtml { get; init; }

    // Structured renderers
    public IReadOnlyList<DocBlock>? DocBlocks { get; init; }
    public IReadOnlyList<SheetData>? Sheets { get; init; }
    public IReadOnlyList<ArchiveEntry>? ArchiveEntries { get; init; }
    public IReadOnlyList<InfoRow>? InfoRows { get; init; }
    public IReadOnlyList<SubtitleCue>? SubtitleCues { get; init; }
    public IReadOnlyList<DbTableData>? DbTables { get; init; }

    public string? FontSample { get; init; }
    public string? ModelGlyph { get; init; }

    /// <summary>Geometry for the WebGL viewport (null when the model can't be parsed).</summary>
    public Services.Mesh3D? Mesh { get; init; }

    /// <summary>
    /// Kept non-null on purpose: x:Bind stops updating a path when a segment
    /// is null, which would leave every preview section at its default Visible.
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
