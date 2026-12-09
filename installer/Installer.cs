using Microsoft.Win32;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Principal;
using System.Text;

namespace FileLens.Setup;

/// <summary>Where an existing installation was found.</summary>
internal sealed record InstallInfo(string Directory, string Version, bool PerUser);

/// <summary>
/// Install / repair / uninstall logic. Kept free of UI so the window only has
/// to start a task and report progress.
/// </summary>
internal static class Installer
{
    internal const string AppName = "FileLens 万览";
    internal const string ProgId = "FileLens.Viewer";
    internal const string Version = "1.0.0";

    private const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FileLens";

    /// <summary>Default target when the user has not picked a folder yet.</summary>
    internal static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "FileLens");

    // ── Detection ───────────────────────────────────────────────────
    /// <summary>
    /// Looks for an existing install through the uninstall registry entry and
    /// then the conventional folder. Returns null when the app is absent.
    /// </summary>
    internal static InstallInfo? Detect()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = root.OpenSubKey(UninstallKey);
                if (key?.GetValue("InstallLocation") is string dir &&
                    !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "filelens.exe")))
                {
                    return new InstallInfo(dir,
                        key.GetValue("DisplayVersion") as string ?? "?",
                        root == Registry.CurrentUser);
                }
            }
            catch { }
        }

        // Folder fallback: catches installs whose registry entry was removed.
        foreach (var dir in new[] { DefaultDirectory, PortableViewerFolder() })
        {
            if (dir is not null && File.Exists(Path.Combine(dir, "filelens.exe")))
                return new InstallInfo(dir, "?", true);
        }
        return null;
    }

    private static string? PortableViewerFolder() => null;

    private static bool IsAdmin()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private static bool NeedsElevation(string dir)
    {
        if (IsAdmin()) return false;
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return dir.StartsWith(pf, StringComparison.OrdinalIgnoreCase);
    }

    // ── Install ─────────────────────────────────────────────────────
    /// <summary>
    /// Unpacks the embedded payload into <paramref name="targetDir"/>, then
    /// writes shortcuts, the uninstall entry and file associations.
    /// </summary>
    internal static void Install(string targetDir, bool perUser, IProgress<(int Percent, string Message)> progress)
    {
        progress.Report((0, "准备安装目录…"));
        Directory.CreateDirectory(targetDir);

        progress.Report((5, "正在解压文件…"));
        ExtractPayload(targetDir, progress);

        progress.Report((82, "创建开始菜单快捷方式…"));
        CreateShortcuts(targetDir, perUser);

        progress.Report((90, "写入卸载信息…"));
        WriteUninstallEntry(targetDir, perUser);

        progress.Report((96, "注册文件关联…"));
        try { FileAssociation.Register(targetDir); } catch { }

        progress.Report((100, "安装完成"));
    }

    private static void ExtractPayload(string targetDir, IProgress<(int, string)> progress)
    {
        using var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")
            ?? throw new InvalidOperationException("安装包损坏：找不到内嵌的应用程序数据。");

        using var zip = new ZipArchive(payload, ZipArchiveMode.Read);
        long total = zip.Entries.Sum(e => Math.Max(1, e.Length));
        long done = 0;
        int lastPercent = -1;

        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(Path.Combine(targetDir, entry.FullName));
                continue;
            }

            var dest = Path.Combine(targetDir, entry.FullName.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

            // Overwrite in place: this is also the "repair" path, so stale
            // files from an older build must not survive.
            entry.ExtractToFile(dest, overwrite: true);
            done += Math.Max(1, entry.Length);

            int percent = 5 + (int)(done * 76 / Math.Max(1, total));
            if (percent != lastPercent)
            {
                lastPercent = percent;
                progress.Report((percent, $"正在解压… {percent}%"));
            }
        }
    }

    private static void CreateShortcuts(string targetDir, bool perUser)
    {
        var exe = Path.Combine(targetDir, "filelens.exe");
        var startMenu = perUser
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppName);
        var desktop = perUser
            ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            : Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

        foreach (var dir in new[] { startMenu, desktop })
        {
            try
            {
                Directory.CreateDirectory(dir);
                var link = Path.Combine(dir, $"{AppName}.lnk");
                Shortcut.Create(link, exe, Path.GetDirectoryName(exe)!, AppName, exe);
            }
            catch { }
        }
    }

    private static void WriteUninstallEntry(string targetDir, bool perUser)
    {
        try
        {
            using var root = perUser ? Registry.CurrentUser : Registry.LocalMachine;
            using var key = root.CreateSubKey(UninstallKey, writable: true);

            key.SetValue("DisplayName", AppName);
            key.SetValue("DisplayVersion", Version);
            key.SetValue("Publisher", "FileLens");
            key.SetValue("InstallLocation", targetDir);
            key.SetValue("DisplayIcon", Path.Combine(targetDir, "filelens.exe"));
            key.SetValue("UninstallString",
                $"\"{Path.Combine(targetDir, "filelens.exe")}\"");
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", EstimateSize(targetDir), RegistryValueKind.DWord);

            // Route "Apps & features" removal through this installer's payload.
            var self = Environment.ProcessPath ?? Path.Combine(targetDir, "uninstall.exe");
            key.SetValue("QuietUninstallString", $"\"{self}\" /uninstall");
        }
        catch { }
    }

    private static int EstimateSize(string dir)
    {
        try
        {
            long bytes = new DirectoryInfo(dir)
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Sum(f => f.Length);
            return (int)Math.Min(int.MaxValue, bytes / 1024);
        }
        catch { return 0; }
    }

    // ── Uninstall ───────────────────────────────────────────────────
    /// <summary>Removes files, shortcuts and registry entries. Best effort throughout.</summary>
    internal static void Uninstall(string targetDir, bool perUser, IProgress<(int Percent, string Message)> progress)
    {
        progress.Report((10, "关闭正在运行的程序…"));
        foreach (var p in Process.GetProcessesByName("filelens"))
        {
            try { p.Kill(); p.WaitForExit(2000); } catch { }
        }

        progress.Report((25, "移除文件关联…"));
        try { FileAssociation.Unregister(); } catch { }

        progress.Report((40, "移除快捷方式…"));
        foreach (var link in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName, $"{AppName}.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppName, $"{AppName}.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{AppName}.lnk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), $"{AppName}.lnk"),
        })
        {
            try { if (File.Exists(link)) File.Delete(link); } catch { }
        }

        progress.Report((55, "移除注册表项…"));
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try { root.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); } catch { }
        }
        // User settings (%LOCALAPPDATA%\FileLens) are left intact on purpose so
        // favourites and recents survive a reinstall.

        progress.Report((70, "删除程序文件…"));
        TryDeleteDirectory(targetDir, progress);

        progress.Report((100, "卸载完成"));
    }

    /// <summary>
    /// Deletes the install folder. The running exe cannot remove itself, so a
    /// short-lived helper waits for this process and then deletes the rest.
    /// </summary>
    private static void TryDeleteDirectory(string dir, IProgress<(int, string)> progress)
    {
        if (!Directory.Exists(dir)) return;

        try
        {
            foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); } catch { }
            }
            foreach (var sub in Directory.GetDirectories(dir, "*", SearchOption.AllDirectories)
                         .OrderByDescending(d => d.Length))
            {
                try { Directory.Delete(sub, true); } catch { }
            }
            Directory.Delete(dir, true);
            return;
        }
        catch { }

        // Fallback: hand the leftovers to a detached shell that runs once we exit.
        try
        {
            var script = Path.Combine(Path.GetTempPath(), $"filelens-cleanup-{Guid.NewGuid():N}.cmd");
            File.WriteAllText(script, $"""
                @echo off
                ping 127.0.0.1 -n 4 >nul
                rmdir /s /q "{dir}" 2>nul
                del /f /q "%~f0" 2>nul
                """, Encoding.Default);
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
        }
        catch { }
    }

    // ── Launch ──────────────────────────────────────────────────────
    internal static void Launch(string targetDir)
    {
        var exe = Path.Combine(targetDir, "filelens.exe");
        if (!File.Exists(exe)) return;
        try
        {
            Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                WorkingDirectory = targetDir,
            });
        }
        catch { }
    }

    internal static bool NeedsElevationFor(string dir) => NeedsElevation(dir);
}
