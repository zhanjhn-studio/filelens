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

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        StartPath = ParseStartPath(Environment.GetCommandLineArgs());
        StartIsFile = StartPath is not null && File.Exists(StartPath);

        // Opening a single file (default handler, "Open with", shortcut drop)
        // shows a dedicated viewer window instead of the browsing shell.
        _window = StartIsFile
            ? new ViewerWindow(StartPath!)
            : new MainWindow();

        _window.Activate();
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
