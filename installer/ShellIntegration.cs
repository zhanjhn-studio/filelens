using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Text;

namespace FileLens.Setup;

/// <summary>Creates .lnk files through the Windows shell.</summary>
internal static class Shortcut
{
    /// <summary>Writes a shortcut that points at <paramref name="targetPath"/>.</summary>
    internal static void Create(string linkPath, string targetPath, string workingDir,
        string description, string iconPath)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type is null) return;

        object? shell = null;
        try
        {
            shell = Activator.CreateInstance(type);
            dynamic wsh = shell!;
            dynamic link = wsh.CreateShortcut(linkPath);
            link.TargetPath = targetPath;
            link.WorkingDirectory = workingDir;
            link.Description = description;
            link.IconLocation = iconPath + ",0";
            link.Save();
        }
        catch { }
        finally
        {
            if (shell is not null) Marshal.FinalReleaseComObject(shell);
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

    /// <summary>Tells Explorer that associations changed so icons refresh.</summary>
    internal static void NotifyAssociationsChanged() =>
        SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
}

/// <summary>
/// Registers FileLens as an "Open with" candidate for the formats it can
/// preview. Mirrors scripts/Register-FileLens.ps1 so both routes agree.
/// </summary>
internal static class FileAssociation
{
    private static readonly string[] Extensions =
    {
        // images
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".ico", ".tif", ".tiff", ".heic", ".avif",
        // video / audio
        ".mp4", ".mkv", ".mov", ".webm", ".avi", ".mp3", ".wav", ".flac", ".m4a", ".ogg",
        // documents
        ".pdf", ".docx", ".docm", ".odt", ".xlsx", ".xlsm", ".ods", ".csv", ".pptx", ".ppsx", ".odp",
        ".epub", ".mobi",
        // text / code
        ".txt", ".md", ".json", ".jsonc", ".yaml", ".yml", ".xml", ".ini", ".log",
        ".cs", ".js", ".ts", ".py", ".go", ".rs", ".java", ".sql",
        // archives
        ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".jar", ".apk",
        // 3D
        ".stl", ".obj", ".ply", ".glb", ".gltf", ".off", ".3mf", ".dae",
        // misc
        ".srt", ".vtt", ".ass", ".ttf", ".otf", ".sqlite", ".db",
    };

    internal static void Register(string installDir)
    {
        var exe = Path.Combine(installDir, "filelens.exe");
        var icon = Path.Combine(installDir, "Assets", "FileIcon.ico");
        if (!File.Exists(icon)) icon = exe;

        using (var prog = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Installer.ProgId}"))
        {
            prog.SetValue(null, "FileLens 文件");
            prog.CreateSubKey(@"DefaultIcon")?.SetValue(null, $"\"{icon}\",0");
            prog.CreateSubKey(@"shell\open\command")?.SetValue(null, $"\"{exe}\" \"%1\"");
        }

        // ApplicationName is what makes the app appear in the "Open with" list.
        using (var app = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\filelens.exe"))
        {
            app.SetValue("FriendlyAppName", Installer.AppName);
            app.CreateSubKey(@"shell\open\command")?.SetValue(null, $"\"{exe}\" \"%1\"");
        }

        // OpenWithProgids is the actual "Open with" hook per extension.
        foreach (var ext in Extensions)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(
                    $@"Software\Classes\{ext}\OpenWithProgids");
                key?.SetValue(Installer.ProgId, Array.Empty<byte>(), RegistryValueKind.None);
            }
            catch { }
        }

        try
        {
            using var capped = Registry.CurrentUser.CreateSubKey(
                @"Software\FileLens\Capabilities");
            capped?.SetValue("ApplicationName", Installer.AppName);
            capped?.SetValue("ApplicationDescription", "看清每一种文件");
            using var types = capped?.CreateSubKey("FileAssociations");
            if (types is not null)
                foreach (var ext in Extensions) types.SetValue(ext, Installer.ProgId);

            using var reg = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
            reg?.SetValue(Installer.AppName, @"Software\FileLens\Capabilities");
        }
        catch { }

        Shortcut.NotifyAssociationsChanged();
    }

    internal static void Unregister()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{Installer.ProgId}", false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\filelens.exe", false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\FileLens", false);
        }
        catch { }

        foreach (var ext in Extensions)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    $@"Software\Classes\{ext}\OpenWithProgids", writable: true);
                key?.DeleteValue(Installer.ProgId, throwOnMissingValue: false);
            }
            catch { }
        }

        try
        {
            using var reg = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true);
            reg?.DeleteValue(Installer.AppName, throwOnMissingValue: false);
        }
        catch { }

        Shortcut.NotifyAssociationsChanged();
    }
}
