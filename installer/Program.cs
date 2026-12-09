namespace FileLens.Setup;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // "Apps & features" calls us back with /uninstall once the app is gone.
        if (args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase)))
            return RunSilentUninstall();

        Application.Run(new SetupForm());
        return 0;
    }

    /// <summary>
    /// Removes whatever an existing installation left behind without showing
    /// the installer window. Used by the uninstall entry in Settings.
    /// </summary>
    private static int RunSilentUninstall()
    {
        var info = Installer.Detect();
        if (info is null) return 0;

        try
        {
            Installer.Uninstall(info.Directory, info.PerUser, new Progress<(int, string)>());
            return 0;
        }
        catch
        {
            return 1;
        }
    }
}
