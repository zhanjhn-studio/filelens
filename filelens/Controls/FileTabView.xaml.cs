using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using filelens.Models;
using filelens.ViewModels;

namespace filelens.Controls;

/// <summary>
/// The three-column browser body for a single tab. Every tab instance owns one
/// of these plus its own <see cref="FileTab"/> model, so each tab keeps its own
/// folder listing, selection and preview surface.
/// </summary>
public sealed partial class FileTabView : UserControl
{
    private Border? _activeSplitter;
    private double _dragStartX;
    private double _startWidth;

    /// <summary>The model this view renders. Set once, right after construction.</summary>
    public FileTab Tab { get; private set; } = null!;

    public MainViewModel ViewModel => Tab.ViewModel;

    /// <summary>Raised when a file/folder should open in a brand new tab.</summary>
    public event EventHandler<string>? OpenInNewTabRequested;

    /// <summary>Raised when the user asks for a status message (e.g. palette hint).</summary>
    public event EventHandler<string>? StatusRequested;

    public FileTabView()
    {
        InitializeComponent();
    }

    /// <summary>Binds the view to its tab model.</summary>
    public void Attach(FileTab tab)
    {
        Tab = tab;
        // The preview host belongs to the tab model so it survives tab switches.
        PreviewSurfaceHost.Content = tab.Preview;
    }



    // ── Navigation ──────────────────────────────────────────────────
    private async void Location_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string path) await ViewModel.NavigateToAsync(path);
    }

    // ── File list ───────────────────────────────────────────────────
    private async void FileList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (SelectedFrom(sender) is { } item) await OpenItemAsync(item);
    }

    private FileItem? SelectedFrom(object sender) => sender switch
    {
        ListView lv => lv.SelectedItem as FileItem,
        GridView gv => gv.SelectedItem as FileItem,
        _ => ViewModel.SelectedItem,
    };

    /// <summary>Opens a folder in place, or a file in a viewer window.</summary>
    public async Task OpenItemAsync(FileItem item)
    {
        if (item.IsDirectory)
        {
            await ViewModel.NavigateToAsync(item.FullPath);
        }
        else
        {
            App.OpenViewerWindow(item.FullPath);
        }
    }

    private async void FileList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Typing jumps into the file list: let Enter open the highlighted row.
        if (e.Key != VirtualKey.Enter) return;
        if (ViewModel.SelectedItem is { } item)
        {
            await OpenItemAsync(item);
            e.Handled = true;
        }
    }

    // ── Preview actions ─────────────────────────────────────────────
    private void Detail_Click(object sender, RoutedEventArgs e) => ViewModel.ToggleDetails();

    private void OpenDefault_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is { } item) ViewModel.OpenWithDefaultApp(item.FullPath);
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is { } item) ViewModel.RevealInExplorer(item.FullPath);
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is { } item)
        {
            ViewModel.CopyPath(item.FullPath);
            StatusRequested?.Invoke(this, "已复制路径");
        }
    }

    private void CopyFile_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is not { } item) return;
        Services.FileOperations.CopyToClipboard(item.FullPath);
        StatusRequested?.Invoke(this, $"已复制文件 {item.Name}");
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is { } item)
            Services.FileOperations.Rename(item.FullPath);
    }

    private void Props_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is { } item)
            Services.FileOperations.Props(item.FullPath);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.DeleteSelectedAsync();
    }

    private void Terminal_Click(object sender, RoutedEventArgs e)
    {
        var folder = ViewModel.SelectedItem?.IsDirectory == true
            ? ViewModel.SelectedItem.FullPath
            : ViewModel.CurrentPath;

        if (!string.IsNullOrEmpty(folder))
        {
            Services.FileOperations.OpenTerminal(folder);
            StatusRequested?.Invoke(this, "已在终端中打开");
        }
    }

    private void OpenInWindow_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is { } item) App.OpenViewerWindow(item.FullPath);
    }

    private void LocateInFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedItem is { } item) OpenInNewTabRequested?.Invoke(this, item.FullPath);
    }

    // ── Pane visibility (driven from the shared toggle row) ─────────
    public void SetLocationsPaneVisible(bool visible)
    {
        LocationsPane.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        LeftSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        LeftColumn.Width = visible ? new GridLength(248) : new GridLength(0);
    }

    public void SetPreviewPaneVisible(bool visible)
    {
        PreviewPane.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        RightSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        PreviewColumn.Width = visible ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        ListColumn.Width = visible
            ? new GridLength(2, GridUnitType.Star)
            : new GridLength(1, GridUnitType.Star);
    }

    // ── Drag & drop ─────────────────────────────────────────────────
    private void Tab_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "在 FileLens 中打开";
        }
    }

    private async void Tab_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        var first = items.FirstOrDefault();
        if (first is null) return;

        if (Directory.Exists(first.Path)) await ViewModel.NavigateToAsync(first.Path);
        else if (File.Exists(first.Path)) App.OpenViewerWindow(first.Path);
    }

    // ── Column splitters ────────────────────────────────────────────
    private void Splitter_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border b)
            b.Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"];
    }

    private void Splitter_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border b && _activeSplitter is null)
            b.Background = new SolidColorBrush(Colors.Transparent);
    }

    private void Splitter_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border b) return;
        _activeSplitter = b;
        _dragStartX = e.GetCurrentPoint(BodyGrid).Position.X;
        int which = b.Tag is string s ? int.Parse(s) : 0;
        _startWidth = which == 0 ? LeftColumn.ActualWidth : PreviewColumn.ActualWidth;
        b.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Splitter_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_activeSplitter is null || sender is not Border b) return;
        double dx = e.GetCurrentPoint(BodyGrid).Position.X - _dragStartX;
        int which = b.Tag is string s ? int.Parse(s) : 0;
        if (which == 0)
        {
            LeftColumn.Width = new GridLength(
                Math.Clamp(_startWidth + dx, LeftColumn.MinWidth, LeftColumn.MaxWidth));
        }
        else
        {
            double max = Math.Max(PreviewColumn.MinWidth, BodyGrid.ActualWidth - ListColumn.ActualWidth - 20);
            PreviewColumn.Width = new GridLength(Math.Clamp(_startWidth - dx, PreviewColumn.MinWidth, max));
        }
    }

    private void Splitter_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Border b)
        {
            b.ReleasePointerCapture(e.Pointer);
            b.Background = new SolidColorBrush(Colors.Transparent);
        }
        _activeSplitter = null;
    }
}
