using System.Diagnostics;
using System.IO;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace filelens.Services;

/// <summary>
/// Common file operations launched through the shell. Everything here is
/// delegated to Windows itself, so behaviour matches Explorer instead of
/// reimplementing delete/copy semantics.
/// </summary>
public static class FileOperations
{
    /// <summary>Opens the Explorer copy dialog. The dialog is async; the folder is kept as-is.</summary>
    public static bool Copy(string path) => Shell("/c", $"copy \"{path}\"");

    public static void Cut(string path) => Verb(path, "cut");

    public static void Rename(string path) => Verb(path, "rename");

    public static void Props(string path) => Verb(path, "properties");

    public static bool Delete(string path, bool permanent = false)
    {
        try
        {
            if (Directory.Exists(path))
            {
                if (permanent) Directory.Delete(path, recursive: true);
                else ShellFileOp("delete", path);
            }
            else if (File.Exists(path))
            {
                if (permanent)
                {
                    File.SetAttributes(path, System.IO.FileAttributes.Normal);
                    File.Delete(path);
                }
                else ShellFileOp("delete", path);
            }
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>Puts a file on the clipboard as a real file drop list.</summary>
    public static void CopyToClipboard(string path) => ClipboardFiles(path);

    private static void ClipboardFiles(string path)
    {
        try
        {
            var file = StorageFile.GetFileFromPathAsync(path).AsTask().GetAwaiter().GetResult();
            var pkg = new Windows.ApplicationModel.DataTransfer.DataPackage();
            pkg.SetStorageItems(new List<Windows.Storage.IStorageItem> { file });
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
        }
        catch { }
    }

    public static void NewFolderAt(string parent, string name)
    {
        try
        {
            var dir = Path.Combine(parent, name);
            Directory.CreateDirectory(dir);
        }
        catch { }
    }

    /// <summary>Opens a terminal in the given folder if Windows Terminal is present.</summary>
    public static void OpenTerminal(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo("wt.exe", $"-d \"{folder}\"")
            { UseShellExecute = true });
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", $"/k cd /d \"{folder}\"")
                { UseShellExecute = true });
            }
            catch { }
        }
    }

    private static void ShellFileOp(string verb, string path)
    {
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -WindowStyle Hidden -Command \"(New-Object -ComObject Shell.Application).Namespace(0).ParseName('{path.Replace("'", "''")}').InvokeVerb('{verb}')\"",
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            Process.Start(info);
        }
        catch { }
    }

    private static void Verb(string path, string verb)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -WindowStyle Hidden -Command \"$p=(New-Object -ComObject Shell.Application).Namespace(0).ParseName('{path.Replace("'", "''")}'); if($p){{$p.InvokeVerb('{verb}')}}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            Process.Start(psi);
        }
        catch { }
    }

    private static bool Shell(string shell, string command)
    {
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", command) { UseShellExecute = false, CreateNoWindow = true });
            return true;
        }
        catch { return false; }
    }
}
