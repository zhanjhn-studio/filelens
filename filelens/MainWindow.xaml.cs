using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace filelens;

/// <summary>
/// The application window. Owns the custom title bar and the root Frame.
/// All product UI lives in MainPage.
/// </summary>
public sealed partial class MainWindow : Window
{
    public static MainWindow? Instance { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon("Assets/AppIcon.ico");

        RootFrame.Navigate(typeof(MainPage));
    }

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        if (RootFrame.Content is not MainPage page) return;
        var next = page.CurrentTheme switch
        {
            ElementTheme.Light => ElementTheme.Dark,
            ElementTheme.Dark => ElementTheme.Default,
            _ => ElementTheme.Light,
        };
        page.ApplyTheme(next);
    }
}
