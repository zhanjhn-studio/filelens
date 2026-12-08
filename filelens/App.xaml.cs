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
            var a = argv[i];
            if (a is "--path" or "-p" && i + 1 < argv.Length)
                return argv[++i];
            if (a.StartsWith("--path=", StringComparison.OrdinalIgnoreCase))
                return a[7..].Trim('"');
            // Bare trailing argument: treat as a file/folder path (Open with).
            if (i == argv.Length - 1 && !a.StartsWith('-') &&
                (File.Exists(a) || Directory.Exists(a)))
                return a;
        }
        return null;
    }
}
