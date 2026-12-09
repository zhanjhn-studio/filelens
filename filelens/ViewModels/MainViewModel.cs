using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Microsoft.UI.Xaml;
using filelens.Models;
using filelens.Services;

namespace filelens.ViewModels;

public enum ViewMode { List, Grid }

/// <summary>Ordering applied to the file list.</summary>
public enum SortMode
{
    NameAscending,
    NameDescending,
    SizeLargest,
    SizeSmallest,
    Newest,
    Oldest,
    Type,
}

public sealed record BreadcrumbItem(string Name, string Path)
{
    /// <summary>
    /// BreadcrumbBar renders items by ToString(), so return the segment name.
    /// Without this the bar shows the raw record dump.
    /// </summary>
    public override string ToString() => Name;
}

public sealed class MainViewModel : Observable
{
    private readonly FileSystemService _fs = new();
    private readonly PreviewService _preview = new();
    private readonly List<string> _history = new();
    private int _historyIndex = -1;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _previewCts;

    /// <summary>
    /// Raised for problems the user needs to notice (missing folder, access
    /// denied, unopenable file). The page turns these into an InfoBar.
    /// </summary>
    public event EventHandler<string>? ErrorRaised;

    private void ReportError(string message) => ErrorRaised?.Invoke(this, message);

    public ObservableCollection<FileLocation> Places { get; } = new();
    public ObservableCollection<FileLocation> Drives { get; } = new();
    public ObservableCollection<FileItem> Items { get; } = new();
    public ObservableCollection<FileItem> FilteredItems { get; } = new();
    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = new();

    private string _currentPath = "";
    public string CurrentPath
    {
        get => _currentPath;
        private set
        {
            if (Set(ref _currentPath, value)) UpdateBreadcrumbs();
        }
    }

    private string _searchText = "";
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value)) ApplyFilter();
        }
    }

    private bool _isRecursiveSearch;
    public bool IsRecursiveSearch
    {
        get => _isRecursiveSearch;
        private set => Set(ref _isRecursiveSearch, value);
    }

    private ViewMode _viewMode = ViewMode.List;
    public ViewMode ViewMode
    {
        get => _viewMode;
        set => Set(ref _viewMode, value);
    }

    private SortMode _sortMode = SortMode.NameAscending;
    public SortMode SortMode
    {
        get => _sortMode;
        set
        {
            if (Set(ref _sortMode, value))
            {
                OnPropertyChanged(nameof(SortModeLabel));
                ApplyFilter();
            }
        }
    }

    private string _typeFilter = "";
    /// <summary>Empty means "all"; otherwise a chip name such as Images.</summary>
    public string TypeFilter
    {
        get => _typeFilter;
        set
        {
            if (Set(ref _typeFilter, value ?? "")) ApplyFilter();
        }
    }

    private bool _isLoading;
    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    private string _status = "就绪";
    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    private FileItem? _selectedItem;
    public FileItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (!Set(ref _selectedItem, value)) return;
            foreach (var i in Items) i.IsSelected = ReferenceEquals(i, value);
            OnPropertyChanged(nameof(SelectedMetadata));
            _ = LoadPreviewAsync(value);
        }
    }

    private PreviewResult? _previewResult = PreviewResult.Empty();
    public PreviewResult? PreviewResult
    {
        get => _previewResult;
        private set => Set(ref _previewResult, value);
    }

    public bool HasNoItems => FilteredItems.Count == 0;

    /// <summary>Metadata of the current selection, kept as its own property so
    /// x:Bind re-evaluates when the selection changes.</summary>
    public System.Collections.ObjectModel.ObservableCollection<MetadataRow>? SelectedMetadata
        => _selectedItem?.Metadata;

    private bool _isDetailOpen;
    public bool IsDetailOpen
    {
        get => _isDetailOpen;
        set => Set(ref _isDetailOpen, value);
    }

    private ElementTheme _theme = ElementTheme.Default;
    public ElementTheme Theme
    {
        get => _theme;
        set => Set(ref _theme, value);
    }

    public bool CanGoBack => _historyIndex > 0;
    public bool CanGoForward => _historyIndex >= 0 && _historyIndex < _history.Count - 1;
    public bool CanGoUp => !string.IsNullOrEmpty(CurrentPath) && Directory.GetParent(CurrentPath) is not null;

    public MainViewModel()
    {
        foreach (var loc in _fs.GetQuickLocations())
        {
            if (loc.Group == "磁盘") Drives.Add(loc);
            else Places.Add(loc);
        }
    }

    public async Task InitializeAsync(string? startPath = null)
    {
        var path = !string.IsNullOrEmpty(startPath) && Directory.Exists(startPath)
            ? startPath
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        await NavigateToAsync(path, addToHistory: true);
    }

    public async Task NavigateToAsync(string path, bool addToHistory = true)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (!Directory.Exists(path))
        {
            Status = $"找不到文件夹：{path}";
            ReportError($"找不到文件夹：{path}");
            return;
        }

        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsLoading = true;
        Status = "正在读取目录…";
        IsRecursiveSearch = false;
        _searchText = "";
        OnPropertyChanged(nameof(SearchText));

        if (addToHistory)
        {
            if (_historyIndex >= 0 && _historyIndex < _history.Count - 1)
                _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
            if (_history.Count == 0 || !string.Equals(_history[^1], path, StringComparison.OrdinalIgnoreCase))
                _history.Add(path);
            _historyIndex = _history.Count - 1;
            RaiseNavigation();
        }

        var list = await _fs.ListDirectoryAsync(path);
        if (ct.IsCancellationRequested) return;

        CurrentPath = path;
        Items.Clear();
        foreach (var item in list) Items.Add(item);
        ApplyFilter();
        SelectedItem = null;
        PreviewResult = null;
        IsDetailOpen = false;
        IsLoading = false;
        Status = $"{Items.Count} 个项目";
        RaiseNavigation();
    }

    public async Task OpenAsync(FileItem item)
    {
        if (item.IsDirectory) await NavigateToAsync(item.FullPath);
        else OpenWithDefaultApp(item.FullPath);
    }

    public async Task GoBackAsync()
    {
        if (!CanGoBack) return;
        _historyIndex--;
        await NavigateToAsync(_history[_historyIndex], addToHistory: false);
        RaiseNavigation();
    }

    public async Task GoForwardAsync()
    {
        if (!CanGoForward) return;
        _historyIndex++;
        await NavigateToAsync(_history[_historyIndex], addToHistory: false);
        RaiseNavigation();
    }

    public async Task GoUpAsync()
    {
        var parent = Directory.GetParent(CurrentPath);
        if (parent is not null) await NavigateToAsync(parent.FullName);
    }

    public async Task RefreshAsync() => await NavigateToAsync(CurrentPath, addToHistory: false);

    /// <summary>Enter in the search box: recursive search of the current folder.</summary>
    public async Task SearchRecursiveAsync()
    {
        var query = SearchText?.Trim();
        if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(CurrentPath))
        {
            IsRecursiveSearch = false;
            ApplyFilter();
            return;
        }

        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        IsLoading = true;
        Status = $"正在搜索 “{query}” …";
        IsRecursiveSearch = true;

        var results = await _fs.SearchAsync(CurrentPath, query);
        if (ct.IsCancellationRequested) return;

        Items.Clear();
        foreach (var item in results) Items.Add(item);
        ApplyFilter();
        IsLoading = false;
        Status = $"找到 {Items.Count} 个匹配项";
    }

    public void ClearSearch()
    {
        SearchText = "";
        if (IsRecursiveSearch) _ = RefreshAsync();
    }

    public void ApplyFilter()
    {
        var q = SearchText?.Trim();
        IEnumerable<FileItem> source = Items;
        if (!IsRecursiveSearch && !string.IsNullOrEmpty(q))
            source = source.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase));

        // Optional type filter driven by the SelectorBar in the command area.
        // Folders are navigation, not content: a "图片" filter must still let
        // the user walk into a folder that holds pictures.
        if (TypeFilter is { Length: > 0 })
            source = source.Where(i => i.IsDirectory || MatchesTypeFilter(i, TypeFilter));

        // Folders always sort first unless the user asked for a flat sort.
        IEnumerable<FileItem> ordered = SortMode switch
        {
            SortMode.NameDescending => source.OrderByDescending(i => i.IsDirectory)
                                             .ThenByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            SortMode.SizeLargest => source.OrderByDescending(i => i.IsDirectory)
                                          .ThenByDescending(i => i.Size),
            SortMode.SizeSmallest => source.OrderByDescending(i => i.IsDirectory)
                                           .ThenBy(i => i.Size),
            SortMode.Newest => source.OrderByDescending(i => i.IsDirectory)
                                     .ThenByDescending(i => i.Modified),
            SortMode.Oldest => source.OrderByDescending(i => i.IsDirectory)
                                     .ThenBy(i => i.Modified),
            SortMode.Type => source.OrderByDescending(i => i.IsDirectory)
                                   .ThenBy(i => i.Type.Label, StringComparer.CurrentCultureIgnoreCase)
                                   .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => source.OrderByDescending(i => i.IsDirectory)
                       .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
        };

        FilteredItems.Clear();
        foreach (var i in ordered) FilteredItems.Add(i);
        OnPropertyChanged(nameof(HasNoItems));
        OnPropertyChanged(nameof(ResultSummary));
    }

    /// <summary>True when the item belongs to the selected type chip.</summary>
    private static bool MatchesTypeFilter(FileItem item, string filter) => filter switch
    {
        "Images" => item.Type.Kind == FileKind.Image,
        "Documents" => item.Type.Kind is FileKind.Word or FileKind.Pdf or FileKind.Ebook,
        "Sheets" => item.Type.Kind is FileKind.Excel,
        "Media" => item.Type.Kind is FileKind.Video or FileKind.Audio,
        "Models" => item.Type.Kind == FileKind.Model3D,
        "Archives" => item.Type.Kind == FileKind.Archive,
        "Code" => item.Type.Kind is FileKind.Code or FileKind.Text or FileKind.Markdown,
        _ => true,
    };

    /// <summary>Cycle order used by the sort button / menu.</summary>
    public string SortModeLabel => SortMode switch
    {
        SortMode.NameDescending => "名称（Z→A）",
        SortMode.SizeLargest => "大小（大→小）",
        SortMode.SizeSmallest => "大小（小→大）",
        SortMode.Newest => "修改时间（新→旧）",
        SortMode.Oldest => "修改时间（旧→新）",
        SortMode.Type => "类型",
        _ => "名称（A→Z）",
    };

    public string ResultSummary
    {
        get
        {
            int files = FilteredItems.Count(i => !i.IsDirectory);
            int dirs = FilteredItems.Count(i => i.IsDirectory);
            if (dirs == 0 && files == 0) return "没有匹配的项目";
            if (dirs == 0) return $"{files} 个文件";
            if (files == 0) return $"{dirs} 个文件夹";
            return $"{dirs} 个文件夹 · {files} 个文件";
        }
    }

    public void SelectRelative(int delta)
    {
        if (FilteredItems.Count == 0) return;
        int index = SelectedItem is null ? -1 : FilteredItems.IndexOf(SelectedItem);
        int next = Math.Clamp(index + delta, 0, FilteredItems.Count - 1);
        SelectedItem = FilteredItems[next];
    }

    /// <summary>Handles a file dropped from Explorer (or passed on the command line).</summary>
    public async Task OpenExternalAsync(string path)
    {
        if (!File.Exists(path)) return;
        var dir = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir)) return;
        await NavigateToAsync(dir, addToHistory: true);
        var match = Items.FirstOrDefault(i =>
            string.Equals(i.FullPath, path, StringComparison.OrdinalIgnoreCase));
        if (match is not null) SelectedItem = match;
    }

    public void ToggleDetails(FileItem? item = null)
    {
        var target = item ?? SelectedItem;
        if (target is null) return;
        if (target.Metadata.Count == 0)
            foreach (var row in _fs.ReadMetadata(target)) target.Metadata.Add(row);
        OnPropertyChanged(nameof(SelectedMetadata));
        IsDetailOpen = !IsDetailOpen;
    }

    public void SetTheme(ElementTheme theme) => Theme = theme;

    public void OpenWithDefaultApp(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                ReportError($"文件已不存在：{path}");
                return;
            }
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = $"无法打开：{ex.Message}";
            ReportError($"无法打开“{Path.GetFileName(path)}”：{ex.Message}");
        }
    }

    /// <summary>
    /// Previews a specific file even when it is not part of the current
    /// listing (used by single-file tabs and the command line).
    /// </summary>
    public async Task PreviewFileDirectAsync(string path)
    {
        if (!File.Exists(path))
        {
            ReportError($"文件已不存在：{path}");
            return;
        }
        var item = FileSystemService.ToItem(
            Path.GetFileName(path), path, false, new FileInfo(path).Length, File.GetLastWriteTimeUtc(path));
        _selectedItem = item;
        OnPropertyChanged(nameof(SelectedItem));
        OnPropertyChanged(nameof(SelectedMetadata));
        await LoadPreviewAsync(item);
    }

    public void RevealInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
            { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = $"无法定位：{ex.Message}";
            ReportError($"无法在资源管理器中定位：{ex.Message}");
        }
    }

    public void CopyPath(string path)
    {
        var dp = new Windows.ApplicationModel.DataTransfer.DataPackage();
        dp.SetText(path);
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
        Status = "已复制路径";
    }

    private async Task LoadPreviewAsync(FileItem? item)
    {
        _previewCts?.Cancel();
        _previewCts = new CancellationTokenSource();
        if (item is null)
        {
            PreviewResult = PreviewResult.Empty();
            return;
        }

        var ct = _previewCts.Token;
        Status = $"正在预览 {item.Name} …";
        PreviewResult result;
        try
        {
            result = await _preview.PreviewAsync(item, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            result = PreviewResult.Placeholder(item, $"预览失败：{ex.Message}");
            ReportError($"预览“{item.Name}”失败：{ex.Message}");
        }
        if (ct.IsCancellationRequested) return;
        PreviewResult = result;
        Status = $"{item.Name} · {item.SizeText}";
    }

    public string BuildPathTo(int index)
    {
        if (index < 0 || index >= Breadcrumbs.Count) return CurrentPath;
        return Breadcrumbs[index].Path;
    }

    private void UpdateBreadcrumbs()
    {
        Breadcrumbs.Clear();
        if (string.IsNullOrEmpty(CurrentPath)) return;
        try
        {
            var di = new DirectoryInfo(CurrentPath);
            var chain = new List<BreadcrumbItem>();
            while (di is not null)
            {
                chain.Add(new BreadcrumbItem(
                    string.IsNullOrEmpty(di.Name) ? di.Root.Name.TrimEnd('\\') : di.Name,
                    di.FullName));
                di = di.Parent;
            }
            chain.Reverse();
            foreach (var c in chain) Breadcrumbs.Add(c);
        }
        catch (IOException) { Breadcrumbs.Add(new BreadcrumbItem(CurrentPath, CurrentPath)); }
    }

    private void RaiseNavigation()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        OnPropertyChanged(nameof(CanGoUp));
    }
}
