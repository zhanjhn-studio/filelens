using System;
using System.IO;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using filelens.Models;
using filelens.Services;
using WinRT.Interop;

namespace filelens;

/// <summary>
/// A standalone single-file viewer window, opened when the app is launched as
/// the default handler for a file type. It shows one file's preview filling
/// the window, without the browser chrome of the main page.
/// </summary>
public sealed partial class ViewerWindow : Window
{
    private readonly string _path;
    private ElementTheme _theme = ElementTheme.Default;

    public ViewerWindow(string path)
    {
        InitializeComponent();
        _path = path;

        Title = Path.GetFileName(path);
        TitleText.Text = Path.GetFileName(path);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ReserveCaptionButtons();

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);

        ResizeToReasonableDefault();
        ApplyBackdrop();

        RootGrid.Loaded += async (_, _) => await LoadAsync();
    }

    /// <summary>
    /// When the client area extends into the title bar, the system caption
    /// buttons float above the right edge. Reserve exactly that width so our
    /// own toolbar never sits underneath them.
    /// </summary>
    private void ReserveCaptionButtons()
    {
        try
        {
            var scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
            double width = 0;

            var left = AppWindow.TitleBar.LeftInset;
            var right = AppWindow.TitleBar.RightInset;

            if (right > 0)
            {
                // Inset is in physical pixels; our layout is in DIPs.
                width = right / scale;
            }
            else
            {
                // No reported inset (custom or hidden caption): approximate the
                // three standard buttons at 46 DIPs each plus a small margin.
                width = 3 * 46 + 8;
            }

            CaptionSpacer.Width = new GridLength(Math.Max(width, 40));
        }
        catch
        {
            CaptionSpacer.Width = new GridLength(140);
        }
    }

    private void ResizeToReasonableDefault()
    {
        try
        {
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            var work = area.WorkArea;
            int w = Math.Min(1080, (int)(work.Width * 0.72));
            int h = Math.Min(860, (int)(work.Height * 0.82));
            AppWindow.Resize(new Windows.Graphics.SizeInt32 { Width = w, Height = h });
            AppWindow.Move(new Windows.Graphics.PointInt32
            {
                X = work.X + (work.Width - w) / 2,
                Y = work.Y + (work.Height - h) / 2,
            });
        }
        catch { /* sizing is cosmetic; ignore failures on unusual displays */ }
    }

    private void ApplyBackdrop()
    {
        try
        {
            SystemBackdrop = new MicaBackdrop();
            RootGrid.Background = new SolidColorBrush(Colors.Transparent);
        }
        catch { /* Mica needs Windows 11; the solid brush already covers us */ }
    }

    private async System.Threading.Tasks.Task LoadAsync()
    {
        var info = new FileInfo(_path);
        var isDir = Directory.Exists(_path);

        var item = new FileItem(
            Path.GetFileName(_path.TrimEnd(Path.DirectorySeparatorChar)),
            _path,
            isDir,
            isDir ? 0 : info.Length,
            isDir ? info.LastWriteTimeUtc : info.LastWriteTimeUtc,
            FileTypeRegistry.Resolve(_path, isDir));

        SubtitleText.Text = isDir
            ? "文件夹"
            : $"{item.Type.Label} · {item.SizeText} · {info.LastWriteTime:yyyy-MM-dd HH:mm}";

        if (isDir)
        {
            // Folders have no single-file preview: hand off to the browser.
            OpenInMainApp();
            return;
        }

        try
        {
            var service = new PreviewService();
            var result = await service.PreviewAsync(item);
            await Surface.RenderAsync(result);
        }
        catch (Exception ex)
        {
            await Surface.RenderAsync(PreviewResult.Placeholder(item, $"无法打开该文件：{ex.Message}"));
        }
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        _theme = _theme switch
        {
            ElementTheme.Default => ElementTheme.Light,
            ElementTheme.Light => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        if (Content is FrameworkElement root) root.RequestedTheme = _theme;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e) => OpenInMainApp();

    private void OpenInMainApp()
    {
        var folder = Directory.Exists(_path) ? _path : Path.GetDirectoryName(_path);
        if (string.IsNullOrEmpty(folder)) return;

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe)
            {
                ArgumentList = { "--path", folder },
                UseShellExecute = false,
            });
            Close();
        }
        catch { }
    }

    private void External_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_path)
            {
                UseShellExecute = true,
            });
        }
        catch { }
    }
}
