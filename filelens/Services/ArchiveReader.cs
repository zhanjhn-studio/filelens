using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using filelens.Models;

namespace filelens.Services;

/// <summary>
/// Archive support with no third-party dependency:
///   ZIP            → System.IO.Compression
///   TAR / TGZ      → System.Formats.Tar (+ GZipStream)
///   RAR / 7Z / BZ2 / XZ / ZST containers → bsdtar shipped with Windows 10 1809+
///   Bare .gz       → GZipStream (BCL)
///   Bare .bz2/.xz  → decompressed by bsdtar through a synthesized tar wrapper
/// Every path is bounded and fails soft so a corrupt file never crashes preview.
/// </summary>
internal static class ArchiveReader
{
    private const int MaxEntries = 1500;
    private const long MaxInflate = 64L * 1024 * 1024;

    private static string? _tarPath;
    private static bool _tarProbed;

    public static string? FindTar()
    {
        if (_tarProbed) return _tarPath;
        _tarProbed = true;
        foreach (var p in new[] { @"C:\Windows\System32\tar.exe", @"C:\Windows\System32\bsdtar.exe" })
        {
            if (File.Exists(p)) { _tarPath = p; return _tarPath; }
        }
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathVar.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var c = Path.Combine(dir.Trim(), "tar.exe");
                if (File.Exists(c)) { _tarPath = c; return _tarPath; }
            }
            catch { }
        }
        return null;
    }

    // ── ZIP ─────────────────────────────────────────────────────────
    public static List<ArchiveEntry>? ListZip(string path)
    {
        try
        {
            var entries = new List<ArchiveEntry>();
            using var zip = ZipFile.OpenRead(path);
            foreach (var e in zip.Entries)
            {
                if (entries.Count >= MaxEntries) break;
                entries.Add(new ArchiveEntry(e.FullName, e.Length, string.IsNullOrEmpty(e.Name)));
            }
            return entries;
        }
        catch { return null; }
    }

    // ── TAR / TGZ ───────────────────────────────────────────────────
    public static List<ArchiveEntry>? ListTar(Stream stream)
    {
        try
        {
            var entries = new List<ArchiveEntry>();
            using var reader = new TarReader(stream, leaveOpen: true);
            TarEntry? e;
            while ((e = reader.GetNextEntry()) is not null && entries.Count < MaxEntries)
            {
                var name = e.Name ?? "";
                if (name.Length == 0) continue;
                entries.Add(new ArchiveEntry(name, e.Length, e.EntryType == TarEntryType.Directory));
            }
            return entries;
        }
        catch { return null; }
    }

    // ── Bare GZip ───────────────────────────────────────────────────
    public static (List<ArchiveEntry> entries, long size)? ListGZip(string path, string displayName)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            long total = 0;
            var buf = new byte[81920];
            int n;
            while ((n = gz.Read(buf, 0, buf.Length)) > 0)
            {
                total += n;
                if (total > MaxInflate) break;
            }
            var name = TryReadGzipName(path) ?? displayName;
            return (new List<ArchiveEntry> { new(name, total, false) }, total);
        }
        catch { return null; }
    }

    /// <summary>Reads the original filename stored in the gzip header (FNAME flag).</summary>
    private static string? TryReadGzipName(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.ReadByte() != 0x1F || fs.ReadByte() != 0x8B) return null;
            if (fs.ReadByte() != 8) return null;
            int flags = fs.ReadByte();
            if (flags < 0) return null;
            for (int i = 0; i < 6; i++) fs.ReadByte(); // MTIME(4) XFL OS
            if ((flags & 0x04) != 0) // FEXTRA
            {
                int lo = fs.ReadByte(), hi = fs.ReadByte();
                if (lo < 0 || hi < 0) return null;
                int xlen = lo | (hi << 8);
                for (int i = 0; i < xlen; i++) fs.ReadByte();
            }
            if ((flags & 0x08) == 0) return null; // no FNAME
            var sb = new StringBuilder();
            int c;
            while ((c = fs.ReadByte()) > 0) { sb.Append((char)c); if (sb.Length > 260) break; }
            var name = sb.ToString();
            // gzip FNAME is Latin-1; recover UTF-8 when the bytes form valid UTF-8.
            try
            {
                var bytes = name.Select(ch => (byte)ch).ToArray();
                var utf8 = new UTF8Encoding(false, true).GetString(bytes);
                if (utf8.All(ch => ch >= ' ' || ch == '\t')) return utf8;
            }
            catch { }
            return name;
        }
        catch { return null; }
    }

    // ── bsdtar: list (RAR/7Z/BZ2/XZ/ZST containers) ─────────────────
    public static List<ArchiveEntry>? ListWithTar(string path)
    {
        var tar = FindTar();
        if (tar is null) return null;

        try
        {
            var (code, stdout, _) = Run(tar, new[] { "-tf", path }, 12000);
            if (code != 0 || string.IsNullOrWhiteSpace(stdout)) return null;

            var entries = stdout
                .Split('\n')
                .Select(l => l.TrimEnd('\r'))
                .Where(l => l.Length > 0)
                .Take(MaxEntries)
                .Select(l => new ArchiveEntry(l, -1, l.EndsWith('/') || l.EndsWith('\\')))
                .ToList();
            return entries.Count > 0 ? entries : null;
        }
        catch { return null; }
    }

    // ── Bare .bz2 / .xz / .zst streams ──────────────────────────────
    /// <summary>
    /// Decompresses a single-file stream. Uses the platform's own decoders
    /// (bzip2 / xz / zstd) when they are installed, which is the only reliable
    /// way to handle these codecs without bundling a native library.
    /// Returns null when no decoder is available for the format.
    /// </summary>
    public static byte[]? DecompressStream(string path, string ext)
    {
        var tool = FindStreamTool(ext);
        if (tool is null) return null;

        string? tempDir = null;
        try
        {
            tempDir = Path.Combine(Path.GetTempPath(), "filelens-dec-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            // Stage a copy inside the temp dir so the tool writes beside it and
            // the user's original file is never touched.
            var staged = Path.Combine(tempDir, "payload" + ext);
            File.Copy(path, staged, overwrite: true);

            var (code, _, _) = Run(tool, new[] { "-d", "-f", staged }, 20000);
            if (code != 0) return null;

            var produced = Path.Combine(tempDir, "payload");
            if (!File.Exists(produced))
            {
                produced = Directory.GetFiles(tempDir)
                    .FirstOrDefault(f => !string.Equals(f, staged, StringComparison.OrdinalIgnoreCase)) ?? "";
            }
            if (!File.Exists(produced)) return null;

            var info = new FileInfo(produced);
            if (info.Length > MaxInflate) return null;
            return File.ReadAllBytes(produced);
        }
        catch { return null; }
        finally
        {
            if (tempDir is not null)
                try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    /// <summary>Locates a command-line decoder capable of the given stream suffix.</summary>
    private static string? FindStreamTool(string ext)
    {
        var names = ext.ToLowerInvariant() switch
        {
            ".bz2" => new[] { "bzip2.exe", "bunzip2.exe" },
            ".xz" or ".lzma" => new[] { "xz.exe", "unxz.exe" },
            ".zst" => new[] { "zstd.exe" },
            _ => Array.Empty<string>(),
        };
        if (names.Length == 0) return null;

        // Well-known install locations first, then whatever PATH offers.
        var dirs = new List<string>
        {
            @"C:\Program Files\Git\usr\bin",
            @"C:\Program Files\Git\mingw64\bin",
            @"C:\msys64\usr\bin",
            @"C:\msys64\ucrt64\bin",
        };
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Trim()));

        foreach (var name in names)
        {
            foreach (var dir in dirs)
            {
                if (dir.Length == 0) continue;
                try
                {
                    var candidate = Path.Combine(dir, name);
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
        }
        return null;
    }

    /// <summary>Extracts one entry from any bsdtar-supported archive into a temp folder.</summary>
    public static string? ExtractEntry(string archivePath, string entryPath)
    {
        var tar = FindTar();
        if (tar is null) return null;

        string? tempDir = null;
        try
        {
            tempDir = Path.Combine(Path.GetTempPath(), "filelens-x-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            var (code, _, _) = Run(tar, new[] { "-xf", archivePath, "-C", tempDir, "--", entryPath }, 20000);
            if (code != 0) return null;

            var candidate = Path.Combine(tempDir, entryPath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(candidate) ? candidate : null;
        }
        catch
        {
            if (tempDir is not null) try { Directory.Delete(tempDir, true); } catch { }
            return null;
        }
    }

    // ── process helper ──────────────────────────────────────────────
    private static (int code, string stdout, string stderr) Run(string exe, string[] args, int timeoutMs)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 tar");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();

        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return (-1, "", "timeout");
        }

        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }
}