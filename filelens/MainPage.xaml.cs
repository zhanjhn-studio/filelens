using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;
using filelens.Controls;
using filelens.Models;
using filelens.ViewModels;

namespace filelens;

/// <summary>
/// The browsing shell: a shared command row plus one <see cref="FileTabView"/>
/// per tab. Navigation state (address, search, sort, type filter) is always
/// read from and written to the selected tab, so switching tabs restores that
/// tab's own history and listing.
/// </summary>
public sealed partial class MainPage : Page
{
    /// <summary>Maximum open tabs; beyond this the oldest inactive one is reused.</summary>
    private const int MaxTabs = 12;

    private bool _syncingCommandRow;
    private bool _locationsVisible = true;
    private bool _previewVisible = true;

    public ObservableCollection<FileTab> Tabs { get; } = new();

    public FileTab? ActiveTab =>
        MainTabs.SelectedItem as FileTab;

    /// <summary>Convenience accessor for the active tab's view model.</summary>
    public MainViewModel? ViewModel => ActiveTab?.ViewModel;

    private ElementTheme _theme = ElementTheme.Default;

    /// <summary>Currently applied theme; the title-bar button cycles through it.</summary>
    public ElementTheme CurrentTheme => _theme;

    public MainPage()
    {
        InitializeComponent();
        MainTabs.TabItemsSource = Tabs;
    }

    private async void MainTabs_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyTheme(ParseTheme(App.Settings.Theme));

        if (Tabs.Count == 0)
        {
            var start = App.StartPath;
            if (!string.IsNullOrEmpty(start) && File.Exists(start))
            {
                // "Open with" / --path <file>: show its folder with the file selected,
                // and preview it in the first tab.
                await CreateTabAsync(Path.GetDirectoryName(start), file: start);
            }
            else
            {
                var folder = !string.IsNullOrEmpty(start) && Directory.Exists(start)
                    ? start
                    : App.Settings.LastFolder;
                await CreateTabAsync(folder);
            }
        }

        if (!App.Settings.HasSeenWelcome)
        {
            WelcomeTip.IsOpen = true;
            WelcomeTip.Target = SearchBox;
        }
    }

    // ── Tab management ──────────────────────────────────────────────
    /// <summary>
    /// Creates and selects a tab. <paramref name="path"/> may be a folder or,
    /// together with <paramref name="file"/>, the folder containing that file.
    /// </summary>
    private async Task<FileTab> CreateTabAsync(string? path = null, string? file = null)
    {
        // Reuse the blank tab when the user just opened a fresh one.
        var reuse = Tabs.FirstOrDefault(t => t.IsBlank && !t.IsInitialized && Tabs.Count <= MaxTabs);

        FileTab tab;
        if (reuse is not null)
        {
            tab = reuse;
        }
        else
        {
            if (Tabs.Count >= MaxTabs) CloseLeastRelevantTab();
            tab = new FileTab();
            Tabs.Add(tab);
        }

        // TabView generates the container from TabItemsSource + TabItemTemplate.
        MainTabs.SelectedItem = tab;

        if (!string.IsNullOrEmpty(file) && File.Exists(file))
        {
            await tab.FocusFileAsync(file);
            if (Path.GetDirectoryName(file) is { Length: > 0 } dir && tab.IsInitialized)
                RememberFolder(tab.ViewModel.CurrentPath);
        }
        else
        {
            var folder = !string.IsNullOrEmpty(path) && Directory.Exists(path)
                ? path
                : App.Settings.LastFolder;
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            await tab.InitializeAsync(folder);
            RememberFolder(tab.ViewModel.CurrentPath);
        }

        SyncCommandRow();
        TryApplyPaneVisibility();
        UpdateStatusBar();
        return tab;
    }

    /// <summary>The body view a tab owns; containers come from the item template.</summary>
    private FileTabView? ViewFor(FileTab? tab) => tab?.View;

    /// <summary>Closes the least recently used tab that is not currently selected.</summary>
    private void CloseLeastRelevantTab()
    {
        var victim = Tabs.FirstOrDefault(t => !ReferenceEquals(t, MainTabs.SelectedItem));
        if (victim is null) return;
        Tabs.Remove(victim);
        victim.Dispose();
    }

    private void MainTabs_AddTabButtonClick(TabView sender, object args) => _ = CreateTabAsync();

    private void MainTabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        var tab = args.Tab?.DataContext as FileTab;
        if (tab is null) return;

        Tabs.Remove(tab);
        tab.Dispose();

        // Never leave the window without a tab.
        if (Tabs.Count == 0) _ = CreateTabAsync();
    }

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SyncCommandRow();
        ApplyPaneVisibility();
        UpdateStatusBar();

        // A freshly generated tab starts with its panes at default widths; the
        // shell's current visibility has to be pushed once its view exists.
        if (MainTabs.SelectedItem is FileTab tab)
        {
            tab.View.SetLocationsPaneVisible(_locationsVisible);
            tab.View.SetPreviewPaneVisible(_previewVisible);
        }
    }

    // ── Command row ⇄ active tab ────────────────────────────────────
    /// <summary>
    /// Mirrors the active tab's state into the shared command row. Guarded so
    /// the resulting control events do not echo back into the tab.
    /// </summary>
    private void SyncCommandRow()
    {
        var vm = ViewModel;
        if (vm is null) return;

        _syncingCommandRow = true;
        try
        {
            PathBreadcrumb.ItemsSource = vm.Breadcrumbs;
            SearchBox.Text = vm.SearchText;
            SortLabel.Text = vm.SortModeLabel;
            ViewModeIcon.Glyph = vm.ViewMode == ViewMode.List ? "\uE8FD" : "\uE80A";
            ViewSplitButton.IsChecked = vm.ViewMode == ViewMode.Grid;
            ResultSummaryText.Text = vm.ResultSummary;
            BackButton.IsEnabled = vm.CanGoBack;
            ForwardButton.IsEnabled = vm.CanGoForward;
            UpButton.IsEnabled = vm.CanGoUp;
            DetailsToggle.IsChecked = vm.IsDetailOpen;
            TypeSelector.SelectedItem = TypeSelector.Items
                .OfType<SelectorBarItem>()
                .FirstOrDefault(i => (i.Tag as string ?? "") == vm.TypeFilter);
        }
        finally
        {
            _syncingCommandRow = false;
        }

        AttachTabListeners(vm);
    }

    private MainViewModel? _listening;

    private void AttachTabListeners(MainViewModel vm)
    {
        if (ReferenceEquals(_listening, vm)) return;
        if (_listening is not null)
        {
            _listening.PropertyChanged -= OnActiveViewModelChanged;
            _listening.ErrorRaised -= OnErrorRaised;
        }
        _listening = vm;
        vm.PropertyChanged += OnActiveViewModelChanged;
        vm.ErrorRaised += OnErrorRaised;
    }

    private void OnActiveViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainViewModel vm || !ReferenceEquals(vm, ViewModel)) return;

        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Breadcrumbs):
            case nameof(MainViewModel.CurrentPath):
                PathBreadcrumb.ItemsSource = vm.Breadcrumbs;
                UpdateFavoriteVisual();
                break;
            case nameof(MainViewModel.SearchText):
                if (SearchBox.Text != vm.SearchText) SearchBox.Text = vm.SearchText;
                break;
            case nameof(MainViewModel.SortMode):
                SortLabel.Text = vm.SortModeLabel;
                break;
            case nameof(MainViewModel.CanGoBack):
                BackButton.IsEnabled = vm.CanGoBack;
                break;
            case nameof(MainViewModel.CanGoForward):
                ForwardButton.IsEnabled = vm.CanGoForward;
                break;
            case nameof(MainViewModel.CanGoUp):
                UpButton.IsEnabled = vm.CanGoUp;
                break;
            case nameof(MainViewModel.IsDetailOpen):
                DetailsToggle.IsChecked = vm.IsDetailOpen;
                break;
            case nameof(MainViewModel.ResultSummary):
            case nameof(MainViewModel.FilteredItems):
                ResultSummaryText.Text = vm.ResultSummary;
                break;
            case nameof(MainViewModel.Status):
                UpdateStatusBar();
                break;
        }
    }

    private void OnErrorRaised(object? sender, string message)
    {
        if (!ReferenceEquals(sender, ViewModel)) return;

        NoticeBar.Title = "操作未完成";
        NoticeBar.Message = message;
        NoticeBar.Severity = InfoBarSeverity.Error;
        NoticeBar.IsOpen = true;
    }

    private void UpdateStatusBar()
    {
        StatusText.Text = ViewModel?.Status ?? "就绪";
        TabCountText.Text = $"{Tabs.Count} 个标签页";
    }

    private void RememberFolder(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        App.Settings.LastFolder = path;
        App.Settings.Save();
    }

    // ── Theme ───────────────────────────────────────────────────────
    public void ApplyTheme(ElementTheme theme)
    {
        _theme = theme;
        if (LayoutRoot.XamlRoot?.Content is FrameworkElement root)
            root.RequestedTheme = theme;

        App.Settings.Theme = theme switch
        {
            ElementTheme.Light => "Light",
            ElementTheme.Dark => "Dark",
            _ => "Default",
        };
        App.Settings.Save();
    }

    private static ElementTheme ParseTheme(string? value) => value switch
    {
        "Light" => ElementTheme.Light,
        "Dark" => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    // ── Navigation ──────────────────────────────────────────────────
    private async void Back_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm) await vm.GoBackAsync();
    }

    private async void Forward_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm) await vm.GoForwardAsync();
    }

    private async void Up_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm) await vm.GoUpAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm) await vm.RefreshAsync();
    }

    /// <summary>BreadcrumbBar click: navigate the active tab to that segment.</summary>
    private async void PathBreadcrumb_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Item is BreadcrumbItem crumb && ViewModel is { } vm)
            await vm.NavigateToAsync(crumb.Path);
    }

    // ── Sorting / filtering / view mode ─────────────────────────────
    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem item || item.Tag is not string tag) return;
        if (!Enum.TryParse<SortMode>(tag, out var mode)) return;
        if (ViewModel is not { } vm) return;

        vm.SortMode = mode;
        SortLabel.Text = vm.SortModeLabel;
    }

    private void TypeSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_syncingCommandRow) return;
        if (ViewModel is not { } vm) return;
        vm.TypeFilter = sender.SelectedItem?.Tag as string ?? "";
        ResultSummaryText.Text = vm.ResultSummary;
    }

    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_syncingCommandRow) return;
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput &&
            args.Reason != AutoSuggestionBoxTextChangeReason.ProgrammaticChange) return;
        if (ViewModel is { } vm) vm.SearchText = sender.Text;
    }

    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (ViewModel is not { } vm) return;
        vm.SearchText = sender.Text;
        _ = vm.SearchRecursiveAsync();
    }

    private void ViewMode_Click(SplitButton sender, SplitButtonClickEventArgs args) =>
        SetViewMode(ViewModel?.ViewMode == ViewMode.Grid ? ViewMode.List : ViewMode.Grid);

    private void ListViewMode_Click(object sender, RoutedEventArgs e) => SetViewMode(ViewMode.List);

    private void GridViewMode_Click(object sender, RoutedEventArgs e) => SetViewMode(ViewMode.Grid);

    private void SetViewMode(ViewMode mode)
    {
        if (ViewModel is not { } vm) return;
        vm.ViewMode = mode;
        ViewModeIcon.Glyph = mode == ViewMode.List ? "\uE8FD" : "\uE80A";
        ViewSplitButton.IsChecked = mode == ViewMode.Grid;
        App.Settings.ViewMode = mode.ToString();
        App.Settings.Save();
    }

    // ── Pane toggles (AppBarToggleButton) ───────────────────────────
    private void LocationsToggle_Click(object sender, RoutedEventArgs e)
    {
        _locationsVisible = LocationsToggle.IsChecked == true;
        ApplyPaneVisibility();
    }

    private void PreviewToggle_Click(object sender, RoutedEventArgs e)
    {
        _previewVisible = PreviewToggle.IsChecked == true;
        ApplyPaneVisibility();
    }

    private void DetailsToggle_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        vm.ToggleDetails();
        DetailsToggle.IsChecked = vm.IsDetailOpen;
    }

    /// <summary>Pane visibility is a shell concern, so it applies to every tab.</summary>
    private void ApplyPaneVisibility()
    {
        foreach (var tab in Tabs)
        {
            tab.View.SetLocationsPaneVisible(_locationsVisible);
            tab.View.SetPreviewPaneVisible(_previewVisible);
        }
    }

    /// <summary>
    /// Wrapped variant used during startup: a failing tab must not take the
    /// whole window down before its first frame is shown.
    /// </summary>
    private void TryApplyPaneVisibility()
    {
        try { ApplyPaneVisibility(); }
        catch (Exception ex) { App.LogCrash(ex); }
    }

    // ── Tab strip footer buttons ────────────────────────────────────
    private async void TabDuplicate_Click(object sender, RoutedEventArgs e)
    {
        var folder = ViewModel?.CurrentPath;
        if (string.IsNullOrEmpty(folder)) await CreateTabAsync();
        else await CreateTabAsync(folder);
    }

    private async void TabHome_Click(object sender, RoutedEventArgs e) =>
        await CreateTabAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    // ── New folder / favourite ──────────────────────────────────────
    private async void NewFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || string.IsNullOrEmpty(vm.CurrentPath)) return;

        var box = new TextBox
        {
            PlaceholderText = "文件夹名称",
            Text = "新建文件夹",
            SelectionStart = 5,
        };

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "新建文件夹",
            Content = box,
            PrimaryButtonText = "创建",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        if (await vm.CreateFolderAsync(box.Text))
        {
            NoticeBar.Title = "已创建";
            NoticeBar.Message = $"文件夹“{box.Text.Trim()}”已创建";
            NoticeBar.Severity = InfoBarSeverity.Success;
            NoticeBar.IsOpen = true;
        }
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;

        var message = vm.ToggleFavorite();
        if (string.IsNullOrEmpty(message)) return;

        UpdateFavoriteVisual();
        NoticeBar.Title = message;
        NoticeBar.Message = vm.CurrentPath;
        NoticeBar.Severity = InfoBarSeverity.Informational;
        NoticeBar.IsOpen = true;
    }

    /// <summary>Filled star while the current folder is pinned, hollow otherwise.</summary>
    private void UpdateFavoriteVisual()
    {
        if (ViewModel is not { } vm) return;

        bool pinned = vm.IsFavorite(vm.CurrentPath);
        FavoriteIcon.Glyph = pinned ? "\uE735" : "\uE734";
        FavoriteIcon.Foreground = pinned
            ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"]
            : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        ToolTipService.SetToolTip(FavoriteButton, pinned ? "取消收藏" : "收藏当前文件夹");
    }

    // ── File picker (Ctrl+O) ────────────────────────────────────────
    private async void OpenFile_Click(object sender, RoutedEventArgs e) => await PickFileAsync();

    private async Task PickFileAsync()
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(MainWindow.Instance!));
        picker.FileTypeFilter.Add("*");
        picker.ViewMode = PickerViewMode.Thumbnail;
        picker.SuggestedStartLocation = PickerLocationId.ComputerFolder;

        var file = await picker.PickSingleFileAsync();
        if (file is null) return;

        // Ctrl+O means "preview this in a tab", so keep the browsing context
        // and select the file rather than spawning a viewer window.
        if (ActiveTab is { } tab) await tab.FocusFileAsync(file.Path);
    }

    // ── Keyboard shortcuts ──────────────────────────────────────────
    private async void Page_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = IsDown(VirtualKey.Control);
        var shift = IsDown(VirtualKey.Shift);
        var alt = IsDown(VirtualKey.Menu);

        if (ctrl)
        {
            switch (e.Key)
            {
                case VirtualKey.O: await PickFileAsync(); e.Handled = true; return;
                case VirtualKey.K: SearchBox.Focus(FocusState.Programmatic); e.Handled = true; return;
                case VirtualKey.T: await CreateTabAsync(); e.Handled = true; return;
                case VirtualKey.W: CloseActiveTab(); e.Handled = true; return;
                case VirtualKey.Tab: CycleTab(shift ? -1 : 1); e.Handled = true; return;
                case VirtualKey.L: PathBreadcrumb.Focus(FocusState.Programmatic); e.Handled = true; return;
                case VirtualKey.N when shift: NewFolder_Click(this, new RoutedEventArgs()); e.Handled = true; return;
                case VirtualKey.D when shift: Favorite_Click(this, new RoutedEventArgs()); e.Handled = true; return;
                default: return;
            }
        }

        if (alt && e.Key == VirtualKey.Left) { await SafeBackAsync(); e.Handled = true; return; }
        if (alt && e.Key == VirtualKey.Right) { await SafeForwardAsync(); e.Handled = true; return; }

        // Plain keys must not be hijacked while the user is typing. PreviewKeyDown
        // fires before the control sees the key, so only the global ones pass.
        bool typing = IsTextInputFocused();
        if (typing && e.Key is not (VirtualKey.Escape or VirtualKey.F5)) return;

        switch (e.Key)
        {
            case VirtualKey.Up: ViewModel?.SelectRelative(-1); e.Handled = true; break;
            case VirtualKey.Down: ViewModel?.SelectRelative(1); e.Handled = true; break;
            case VirtualKey.Back:
            case VirtualKey.Left: await SafeUpAsync(); e.Handled = true; break;
            case VirtualKey.Enter:
                if (ViewModel?.SelectedItem is { } sel) await OpenSelectedAsync(sel);
                e.Handled = true;
                break;
            case VirtualKey.Space:
                ViewModel?.ToggleDetails();
                if (ViewModel is { } d) DetailsToggle.IsChecked = d.IsDetailOpen;
                e.Handled = true;
                break;
            case VirtualKey.Escape:
                if (ViewModel is { } esc) esc.IsDetailOpen = false;
                ViewModel?.ClearSearch();
                NoticeBar.IsOpen = false;
                e.Handled = true;
                break;
            case VirtualKey.F5:
                if (ViewModel is { } r) await r.RefreshAsync();
                e.Handled = true;
                break;
        }
    }

    private async Task SafeUpAsync()
    {
        if (ViewModel is { } vm) await vm.GoUpAsync();
    }

    private async Task SafeBackAsync()
    {
        if (ViewModel is { } vm) await vm.GoBackAsync();
    }

    private async Task SafeForwardAsync()
    {
        if (ViewModel is { } vm) await vm.GoForwardAsync();
    }

    private async Task OpenSelectedAsync(FileItem item)
    {
        if (ActiveTab is not { } tab) return;
        if (ViewFor(tab) is { } view) await view.OpenItemAsync(item);
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>
    /// True when focus sits in a control that consumes plain typing, so single
    /// keys such as arrows or Enter are left to it.
    /// </summary>
    private bool IsTextInputFocused() =>
        FocusManager.GetFocusedElement(XamlRoot) is TextBox or AutoSuggestBox or PasswordBox
            or RichEditBox or ComboBox;

    private void CloseActiveTab()
    {
        if (MainTabs.SelectedItem is not FileTab tab) return;
        Tabs.Remove(tab);
        tab.Dispose();
        if (Tabs.Count == 0) _ = CreateTabAsync();
    }

    private void CycleTab(int delta)
    {
        if (Tabs.Count < 2) return;
        var current = MainTabs.SelectedItem as FileTab;
        int index = current is null ? -1 : Tabs.IndexOf(current);
        if (index < 0) index = 0;
        int next = ((index + delta) % Tabs.Count + Tabs.Count) % Tabs.Count;
        MainTabs.SelectedItem = Tabs[next];
    }

    // ── Page-level drag & drop ──────────────────────────────────────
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
        if (first is null) return;

        if (Directory.Exists(first.Path)) await CreateTabAsync(first.Path);
        else if (File.Exists(first.Path)) App.OpenViewerWindow(first.Path);
    }

    // ── First-run guide ─────────────────────────────────────────────
    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        // Nothing to do here yet: tab creation is driven by MainTabs_Loaded.
    }

    private async void WelcomeTip_ActionClick(TeachingTip sender, object args)
    {
        sender.IsOpen = false;
        await CreateTabAsync(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    private void WelcomeTip_Closed(TeachingTip sender, TeachingTipClosedEventArgs args)
    {
        App.Settings.HasSeenWelcome = true;
        App.Settings.Save();
    }
}
