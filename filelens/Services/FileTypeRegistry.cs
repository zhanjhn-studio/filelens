using filelens.Models;

namespace filelens.Services;

/// <summary>
/// Maps an extension to a <see cref="FileKind"/> and a human label.
/// Ported from the extension table of the original FileLens project; kept as
/// plain data so it can later be replaced by a user-editable JSON mapping.
/// </summary>
public static class FileTypeRegistry
{
    private static readonly Dictionary<string, (FileKind Kind, string Label)> Map = Build();

    public static FileTypeInfo Resolve(string path, bool isDirectory)
    {
        if (isDirectory) return FileTypeInfo.For(FileKind.Folder, "文件夹");

        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        return Map.TryGetValue(ext, out var hit)
            ? new FileTypeInfo(hit.Kind, hit.Label, FileTypeInfo.GlyphFor(hit.Kind), FileTypeInfo.AccentFor(hit.Kind))
            : FileTypeInfo.For(FileKind.Unknown, string.IsNullOrEmpty(ext) ? "文件" : ext.ToUpperInvariant() + " 文件");
    }

    /// <summary>True when the extension belongs to a family we can preview natively today.</summary>
    public static bool IsNativelyPreviewable(FileKind kind) => kind is
        FileKind.Image or FileKind.VectorImage or FileKind.Text or FileKind.Code or
        FileKind.Markdown or FileKind.Json or FileKind.Binary or FileKind.Unknown;

    private static Dictionary<string, (FileKind, string)> Build()
    {
        var m = new Dictionary<string, (FileKind, string)>(StringComparer.OrdinalIgnoreCase);

        void Add(FileKind kind, string label, params string[] exts)
        {
            foreach (var e in exts) m[e] = (kind, label);
        }

        Add(FileKind.Image, "图像",
            "jpg", "jpeg", "jpe", "jfif", "png", "apng", "gif", "webp", "avif", "bmp",
            "ico", "tif", "tiff", "heic", "heif", "psd", "jxl", "qoi", "dds", "tga",
            "pcx", "pbm", "pgm", "ppm", "hdr", "exr", "cur", "emf", "wmf");
        Add(FileKind.VectorImage, "矢量图", "svg", "svgz", "eps", "ai", "pdf-svg");
        Add(FileKind.Design, "设计稿", "psb", "xd", "sketch", "fig", "afdesign", "cdr");

        Add(FileKind.Video, "视频",
            "mp4", "m4v", "mov", "webm", "mkv", "ogv", "ogg-video", "avi", "wmv",
            "flv", "mpeg", "mpg", "mpe", "ts", "m2ts", "mts", "3gp", "3g2", "vob",
            "rm", "rmvb", "asf", "divx", "f4v", "m4p");
        Add(FileKind.Audio, "音频",
            "mp3", "wav", "flac", "aac", "m4a", "m4b", "ogg", "oga", "opus", "wma",
            "aiff", "aif", "alac", "ape", "wv", "dsf", "dff", "amr", "au", "caf",
            "mid", "midi", "mp2", "ac3", "dts");

        Add(FileKind.Model3D, "3D 模型",
            "glb", "gltf", "stl", "obj", "ply", "3mf", "amf", "fbx", "dae", "3ds",
            "usdz", "usd", "usda", "usdc", "gcode", "kmz", "kml", "off", "wrl", "vrml",
            "blend", "max", "c4d", "ma", "mb", "skp", "step", "stp", "iges", "igs",
            "3dm", "rvt", "dwg", "dxf", "ifc", "lwo", "lws", "abc", "x3d");

        Add(FileKind.Pdf, "PDF 文档", "pdf");
        Add(FileKind.Word, "Word 文档",
            "docx", "docm", "dotx", "dotm", "doc", "dot", "wps", "rtf", "odt", "ott",
            "pages");
        Add(FileKind.Excel, "电子表格",
            "xlsx", "xlsm", "xltx", "xltm", "xls", "xlsb", "ods", "ots", "csv", "tsv",
            "numbers", "dif", "slk");
        Add(FileKind.PowerPoint, "演示文稿",
            "pptx", "pptm", "ppsx", "ppsm", "potx", "potm", "ppt", "pps", "pot",
            "odp", "otp", "key");
        Add(FileKind.Ebook, "电子书", "epub", "mobi", "azw", "azw3", "fb2", "djvu", "djv", "cbz", "cbr");

        Add(FileKind.Markdown, "Markdown", "md", "markdown", "mdown", "mkd", "rmd");
        Add(FileKind.Json, "JSON", "json", "jsonl", "ndjson", "geojson", "json5", "jsonc");
        Add(FileKind.Html, "网页", "html", "htm", "xhtml", "mhtml", "mht", "shtml");
        Add(FileKind.Code, "代码/配置",
            "cs", "js", "mjs", "cjs", "ts", "tsx", "jsx", "py", "pyw", "java", "kt", "kts",
            "c", "h", "cpp", "cc", "cxx", "hpp", "hxx", "rs", "go", "rb", "php", "swift",
            "m", "mm", "scala", "groovy", "sh", "bash", "zsh", "ps1", "psm1", "psd1",
            "bat", "cmd", "sql", "lua", "pl", "pm", "r", "dart", "vue", "svelte",
            "css", "scss", "sass", "less", "xml", "yaml", "yml", "toml", "ini", "cfg",
            "conf", "properties", "env", "gradle", "cmake", "makefile", "dockerfile",
            "gitignore", "gitattributes", "editorconfig", "asm", "s", "v", "sv", "vhd",
            "proto", "graphql", "gql", "tf", "hcl", "nix", "el", "clj", "ex", "exs",
            "erl", "hs", "fs", "fsx", "vb", "pas", "d", "nim", "zig", "sol", "ipynb");
        Add(FileKind.Text, "文本", "txt", "text", "log", "nfo", "readme", "me", "csv-note", "sub", "cue");
        Add(FileKind.Subtitle, "字幕", "srt", "vtt", "ass", "ssa", "sbv", "ttml", "dfxp");
        Add(FileKind.Font, "字体", "ttf", "otf", "woff", "woff2", "ttc", "eot", "pfb", "fon", "fnt", "otc");
        Add(FileKind.Database, "数据库", "sqlite", "sqlite3", "db", "db3", "mdb", "accdb", "dbf", "parquet");

        Add(FileKind.Archive, "压缩包",
            "zip", "rar", "7z", "tar", "gz", "tgz", "bz2", "tbz2", "xz", "txz", "zst",
            "cab", "iso", "img", "arj", "lzh", "lha", "z", "br", "lz4", "jar", "war",
            "ear", "apk", "ipa", "whl", "crx", "xpi", "deb", "rpm", "dmg", "vhd", "vhdx");
        Add(FileKind.Email, "邮件", "eml", "msg", "mbox", "pst", "ost", "ics", "vcf");
        Add(FileKind.Executable, "程序", "exe", "dll", "sys", "msi", "appx", "msix", "com", "scr", "drv", "ocx");
        Add(FileKind.Binary, "二进制", "bin", "dat", "hex", "rom", "sav", "pak", "class", "so", "dylib", "o", "obj-lib", "pdb");

        return m;
    }
}
