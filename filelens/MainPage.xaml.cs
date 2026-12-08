using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;
using filelens.Models;
using filelens.Services;
using filelens.ViewModels;

namespace filelens;

public sealed partial class MainPage : Page
{
    public MainViewModel ViewModel { get; } = new();

    private Border? _activeSplitter;
    private double _dragStartX;
    private double _startWidth;

    public MainPage()
    {
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyTheme(ElementTheme.Default);
        UpdateViewModeIcon();

        var start = App.StartPath;
        if (!string.IsNullOrEmpty(start) && File.Exists(start))
        {
            // "Open with" / --path <file>: open its folder and select it.
            var dir = Path.GetDirectoryName(start);
            await ViewModel.InitializeAsync(dir);
            await ViewModel.OpenExternalAsync(start);
        }
        else
        {
            await ViewModel.InitializeAsync(start);
        }
    }

    public void ApplyTheme(ElementTheme theme)
    {
        ViewModel.SetTheme(theme);
        if (LayoutRoot.XamlRoot?.Content is FrameworkElement root)
            root.RequestedTheme = theme;
    }

    /// <summary>
    /// The preview host composes its own visual tree for each format, so we
    /// just hand it the result whenever the ViewModel produces a new one.
    /// </summary>
    private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.PreviewResult))
            await PreviewSurface.RenderAsync(ViewModel.PreviewResult);
    }

    // ── Navigation ──────────────────────────────────────────────────
    private async void Back_Click(object sender, RoutedEventArgs e) => await ViewModel.GoBackAsync();
    private async void Forward_Click(object sender, RoutedEventArgs e) => await ViewModel.GoForwardAsync();
    private async void Up_Click(object sender, RoutedEventArgs e) => await ViewModel.GoUpAsync();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private async void Location_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string path)
            await ViewModel.NavigateToAsync(path);
    }

    private async void Breadcrumb_Click(object sender, RoutedEventArgs e)
    {
        if (sender is HyperlinkButton b && b.DataContext is BreadcrumbItem crumb)
            await ViewModel.NavigateToAsync(crumb.Path);
    }

    /// <summary>BreadcrumbBar click: Item is the BreadcrumbItem for that segment.</summary>
    private async void PathBreadcrumb_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Item is BreadcrumbItem crumb)
            await ViewModel.NavigateToAsync(crumb.Path);
    }

    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem item && item.Tag is string tag &&
            Enum.TryParse<SortMode>(tag, out var mode))
        {
            ViewModel.SortMode = mode;
        }
    }

    private void TypeSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        ViewModel.TypeFilter = sender.SelectedItem?.Tag as string ?? "";
    }

    // ── File list ───────────────────────────────────────────────────
    private async void FileList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((sender as ListView)?.SelectedItem is FileItem a) await ViewModel.OpenAsync(a);
        else if ((sender as GridView)?.SelectedItem is FileItem b) await ViewModel.OpenAsync(b);
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        // Live filtering happens through the bound SearchText property.
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput ||
            args.Reason == AutoSuggestionBoxTextChangeReason.ProgrammaticChange)
        {
            ViewModel.SearchText = sender.Text;
        }
    }

    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        ViewModel.SearchText = sender.Text;
        _ = ViewModel.SearchRecursiveAsync();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e) => ViewModel.ClearSearch();

    private void ViewMode_Click(SplitButton sender, SplitButtonClickEventArgs args)
    {
        ViewModel.ViewMode = ViewModel.ViewMode == ViewMode.List ? ViewMode.Grid : ViewMode.List;
        UpdateViewModeIcon();
    }

    private void ListViewMode_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ViewMode = ViewMode.List;
        UpdateViewModeIcon();
    }

    private void GridViewMode_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ViewMode = ViewMode.Grid;
        UpdateViewModeIcon();
    }

    private void UpdateViewModeIcon() =>
        ViewModeIcon.Glyph = ViewModel.ViewMode == ViewMode.List ? "\uE8FD" : "\uE80A";

    // ── File picker (Ctrl+O) ────────────────────────────────────────
    private async void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(MainWindow.Instance!));
        picker.FileTypeFilter.Add("*");
        picker.ViewMode = PickerViewMode.Thumbnail;
        picker.SuggestedStartLocation = PickerLocationId.ComputerFolder;
        var file = await picker.PickSingleFileAsync();
        if (file is not null) await ViewModel.OpenExternalAsync(file.Path);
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
        if (ViewModel.SelectedItem is { } item) ViewModel.CopyPath(item.FullPath);
    }

    // ── Keyboard shortcuts ──────────────────────────────────────────
    private async void Page_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var alt = Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (ctrl && e.Key == Windows.System.VirtualKey.O)
        {
            OpenFile_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (ctrl && e.Key == Windows.System.VirtualKey.K)
        {
            SearchBox.Focus(FocusState.Programmatic);
            e.Handled = true;
            return;
        }
        if (ctrl) return;
        if (alt && e.Key == Windows.System.VirtualKey.Left) { await ViewModel.GoBackAsync(); e.Handled = true; return; }
        if (alt && e.Key == Windows.System.VirtualKey.Right) { await ViewModel.GoForwardAsync(); e.Handled = true; return; }

        switch (e.Key)
        {
            case Windows.System.VirtualKey.Up: ViewModel.SelectRelative(-1); e.Handled = true; break;
            case Windows.System.VirtualKey.Down: ViewModel.SelectRelative(1); e.Handled = true; break;
            case Windows.System.VirtualKey.Back:
            case Windows.System.VirtualKey.Left: await ViewModel.GoUpAsync(); e.Handled = true; break;
            case Windows.System.VirtualKey.Enter:
                if (ViewModel.SelectedItem is { } sel) await ViewModel.OpenAsync(sel);
                e.Handled = true; break;
            case Windows.System.VirtualKey.Space:
                if (ViewModel.SelectedItem is { } sp) ViewModel.ToggleDetails(sp);
                e.Handled = true; break;
            case Windows.System.VirtualKey.Escape:
                ViewModel.IsDetailOpen = false;
                ViewModel.ClearSearch();
                e.Handled = true; break;
            case Windows.System.VirtualKey.F5: await ViewModel.RefreshAsync(); e.Handled = true; break;
        }
    }

    // ── Drag & drop ─────────────────────────────────────────────────
    private void Page_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "在 FileLens 中打开";
        }
    }

    private async void Page_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        var first = items.FirstOrDefault();
        if (first is not null && File.Exists(first.Path))
            await ViewModel.OpenExternalAsync(first.Path);
        else if (first is not null && Directory.Exists(first.Path))
            await ViewModel.NavigateToAsync(first.Path);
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
            b.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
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
            b.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }
        _activeSplitter = null;
    }
}
