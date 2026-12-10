using Microsoft.UI.Xaml;
using System.IO;

namespace filelens;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    private Window? _window;

    /// <summary>
    /// A file or folder passed on the command line / "Open with".
    /// </summary>
    public static string? StartPath { get; private set; }

    /// <summary>True when launched straight at a file, which opens a viewer window.</summary>
    public static bool StartIsFile { get; private set; }

    /// <summary>Settings shared by every window of this process.</summary>
    public static Services.AppSettings Settings { get; private set; } = new();

    public App()
    {
        InitializeComponent();
        Settings = Services.AppSettings.Load();
        UnhandledException += (_, e) => LogCrash(e.Exception);
    }

    /// <summary>
    /// Minimal crash trail. WinUI turns unhandled exceptions into an opaque
    /// 0xc000027b fault, so the message is kept on disk for diagnosis.
    /// </summary>
    internal static void LogCrash(Exception ex) => LogText(ex.ToString());

    internal static void LogText(string text)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FileLens");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"),
                $"--- {DateTime.Now:O} ---{Environment.NewLine}{text}{Environment.NewLine}");
        }
        catch { }
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        // "--info" answers "is this the native build on this machine?" without
        // opening a window, which is how an ARM64 deployment gets verified.
        var argv = Environment.GetCommandLineArgs();
        if (argv.Skip(1).Any(a => a.Equals("--info", StringComparison.OrdinalIgnoreCase)))
        {
            RunInfoReport();
            Exit();
            return;
        }

        StartPath = ParseStartPath(argv);
        StartIsFile = StartPath is not null && File.Exists(StartPath);

        // Opening a single file (default handler, "Open with", shortcut drop)
        // shows a dedicated viewer window instead of the browsing shell.
        _window = StartIsFile
            ? new ViewerWindow(StartPath!)
            : new MainWindow();

        _window.Activate();
    }

    /// <summary>
    /// Opens a file in its own viewer window. A fresh process is started for
    /// each request so several previews can be on screen at once — a second
    /// window inside this process would need its own dispatcher plumbing.
    /// </summary>
    public static void OpenViewerWindow(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
            psi.ArgumentList.Add("--path");
            psi.ArgumentList.Add(path);
            System.Diagnostics.Process.Start(psi);
        }
        catch
        {
            try
            {
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch { }
        }
    }

    /// <summary>Starts another browser window on a folder.</summary>
    public static void OpenBrowserWindow(string folder)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
            psi.ArgumentList.Add("--path");
            psi.ArgumentList.Add(folder);
            System.Diagnostics.Process.Start(psi);
        }
        catch { }
    }

    /// <summary>
    /// Prints the build report for <c>--info</c>. The app is a WinExe with no
    /// console of its own: when started from a terminal the console is attached
    /// so the text lands there, otherwise it goes to the crash log folder and
    /// the file is revealed, so the information is never simply lost.
    /// </summary>
    private static void RunInfoReport()
    {
        var report = Services.BuildInfo.Report();
        string? path = null;

        try
        {
            if (NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS))
            {
                Console.Out.Write(report);
                Console.Out.Flush();
                return;
            }
        }
        catch { }

        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FileLens");
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "info.txt");
            File.WriteAllText(path, report);
        }
        catch { }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = path ?? "notepad.exe",
                UseShellExecute = true,
            });
        }
        catch { }
    }

    private static class NativeMethods
    {
        internal const int ATTACH_PARENT_PROCESS = -1;

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        internal static extern bool AttachConsole(int processId);
    }

    internal static string? ParseStartPath(string[] argv)
    {
        for (int i = 1; i < argv.Length; i++)
        {
            var a = (argv[i] ?? "").Trim();
            if (a.Length == 0) continue;

            if (a is "--path" or "-p" && i + 1 < argv.Length)
                return Unquote(argv[++i]);

            if (a.StartsWith("--path=", StringComparison.OrdinalIgnoreCase))
                return Unquote(a[7..]);

            // Explorer sometimes hands over a quoted path, a file:// URI, or a
            // relative path (e.g. launched from a shortcut's working dir).
            if (a.StartsWith('-')) continue;

            var candidate = Unquote(a);
            if (candidate.StartsWith("file://", StringComparison.OrdinalIgnoreCase) &&
                Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && uri.IsFile)
                candidate = uri.LocalPath;

            try { candidate = Path.GetFullPath(candidate); } catch { }

            if (File.Exists(candidate) || Directory.Exists(candidate))
                return candidate;
        }
        return null;
    }

    /// <summary>Strips surrounding quotes and stray whitespace from an argument.</summary>
    private static string Unquote(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"') s = s[1..^1];
        return s.Trim().Trim('"');
    }
}
