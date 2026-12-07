namespace filelens.Models;

/// <summary>
/// The coarse family a file belongs to. This is deliberately not the same as
/// "which renderer handles it": the registry answers the family, the preview
/// service decides whether a native WinUI renderer exists for that family.
/// </summary>
public enum FileKind
{
    Folder,
    Image,
    VectorImage,
    Video,
    Audio,
    Model3D,
    Pdf,
    Word,
    Excel,
    PowerPoint,
    Ebook,
    Text,
    Code,
    Markdown,
    Json,
    Html,
    Archive,
    Email,
    Subtitle,
    Font,
    Database,
    Design,
    Executable,
    Binary,
    Recognized,
    Unknown,
}

public sealed record FileTypeInfo(FileKind Kind, string Label, string Glyph, string Accent)
{
    public static FileTypeInfo For(FileKind kind, string label) =>
        new(kind, label, GlyphFor(kind), AccentFor(kind));

    public static string GlyphFor(FileKind kind) => kind switch
    {
        FileKind.Folder => "\uE8B7",
        FileKind.Image or FileKind.VectorImage or FileKind.Design => "\uEB9F",
        FileKind.Video => "\uE714",
        FileKind.Audio => "\uEC4F",
        FileKind.Email => "\uE715",
        FileKind.Font => "\uE8D2",
        FileKind.Archive => "\uE8B7",
        FileKind.Code or FileKind.Json or FileKind.Html => "\uE943",
        FileKind.Model3D => "\uE809",
        FileKind.Database => "\uE8A5",
        FileKind.Executable => "\uE7B8",
        _ => "\uE7C3",
    };

    public static string AccentFor(FileKind kind) => kind switch
    {
        FileKind.Folder or FileKind.Archive => "#C79A3A",
        FileKind.Image or FileKind.VectorImage or FileKind.Design => "#3C8CE7",
        FileKind.Video => "#B04FC4",
        FileKind.Audio => "#D2784A",
        FileKind.Model3D => "#4FA88B",
        FileKind.Pdf or FileKind.Word or FileKind.Ebook => "#D2544A",
        FileKind.Excel => "#3C9A63",
        FileKind.PowerPoint => "#D2763C",
        FileKind.Code or FileKind.Json or FileKind.Html or FileKind.Text or FileKind.Markdown => "#5B7FC7",
        FileKind.Database => "#7A6BC4",
        FileKind.Font => "#B05C8A",
        FileKind.Executable => "#8A6BD0",
        _ => "#7A8794",
    };
}
