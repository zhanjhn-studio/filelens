using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using filelens.Controls;
using filelens.Models;
using filelens.Services;

namespace filelens.ViewModels;

/// <summary>
/// One browsable tab. A tab owns its own directory listing, history stack and
/// preview surface, so switching tabs never reloads the folder or re-decodes
/// the image / video that tab was showing.
/// </summary>
public sealed class FileTab : Observable, IDisposable
{
    public string Id { get; } = Guid.NewGuid().ToString("N");

    /// <summary>Owned view model: listing, sorting, filtering, history.</summary>
    public MainViewModel ViewModel { get; } = new();

    /// <summary>
    /// Owned preview surface. It lives in the visual tree of the tab view, so
    /// media players and WebView2 instances stay alive across tab switches.
    /// </summary>
    public PreviewHost Preview { get; } = new();

    /// <summary>
    /// The three-column body for this tab, created on first access. TabView
    /// picks the content up through its item template, which is the only way
    /// that content gets measured.
    /// </summary>
    public Controls.FileTabView View { get; }

    /// <summary>Header shown in the tab strip.</summary>
    public string TabHeader => Header;

    private string _header = "新标签页";
    public string Header
    {
        get => _header;
        private set
        {
            if (Set(ref _header, value)) OnPropertyChanged(nameof(ToolTip));
        }
    }

    private string? _iconGlyph = "\uE8B7";
    public string? IconGlyph
    {
        get => _iconGlyph;
        private set => Set(ref _iconGlyph, value);
    }

    /// <summary>Hover text: the directory being browsed.</summary>
    public string ToolTip =>
        string.IsNullOrEmpty(ViewModel.CurrentPath) ? Header : $"{Header}\n{ViewModel.CurrentPath}";

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    private string? _errorMessage;
    /// <summary>Last navigation / open failure, surfaced through an InfoBar.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            if (Set(ref _errorMessage, value)) OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool IsInitialized { get; private set; }

    public FileTab()
    {
        View = new Controls.FileTabView();
        View.Attach(this);

        ViewModel.PropertyChanged += OnViewModelChanged;
        ViewModel.ErrorRaised += OnErrorRaised;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.CurrentPath):
                UpdateHeader();
                break;
            case nameof(MainViewModel.IsLoading):
                IsBusy = ViewModel.IsLoading;
                break;
            case nameof(MainViewModel.PreviewResult):
                _ = RenderPreviewAsync(ViewModel.PreviewResult);
                break;
        }
    }

    private void OnErrorRaised(object? sender, string message) => ErrorMessage = message;

    /// <summary>Feeds the tab's own preview surface with the new result.</summary>
    private async Task RenderPreviewAsync(PreviewResult? result)
    {
        try { await Preview.RenderAsync(result); }
        catch (Exception ex) { ErrorMessage = $"预览失败：{ex.Message}"; }
    }

    // ── Navigation ──────────────────────────────────────────────────
    public Task InitializeAsync(string? path = null)
    {
        if (IsInitialized) return Task.CompletedTask;
        IsInitialized = true;
        // Sidebar sections are populated from settings when the tab first
        // loads, so the view is guaranteed to exist before they are filled.
        ViewModel.ReloadSidebar();
        return ViewModel.InitializeAsync(path);
    }

    public async Task NavigateAsync(string path)
    {
        IsInitialized = true;
        await ViewModel.NavigateToAsync(path);
    }

    public async Task OpenFileAsync(string path)
    {
        IsInitialized = true;
        await ViewModel.OpenExternalAsync(path);
    }

    /// <summary>
    /// Points the tab at a file without needing its folder listed first; used
    /// when a tab is opened for a single file from the command line.
    /// </summary>
    public async Task FocusFileAsync(string path)
    {
        IsInitialized = true;
        await ViewModel.OpenExternalAsync(path);
        if (ViewModel.SelectedItem is null)
        {
            // Not visible in the listing (hidden, filtered or outside the
            // folder): preview it directly so the tab is still useful.
            await ViewModel.PreviewFileDirectAsync(path);
        }
    }

    private void UpdateHeader()
    {
        var path = ViewModel.CurrentPath;
        if (string.IsNullOrEmpty(path))
        {
            Header = "新标签页";
            IconGlyph = "\uE8B7";
            return;
        }

        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        Header = string.IsNullOrEmpty(name) ? path : name;
        IconGlyph = "\uE8B7";
    }

    /// <summary>True when the tab is showing nothing worth keeping.</summary>
    public bool IsBlank => string.IsNullOrEmpty(ViewModel.CurrentPath);

    public void Dispose()
    {
        ViewModel.PropertyChanged -= OnViewModelChanged;
        ViewModel.ErrorRaised -= OnErrorRaised;
        try { Preview.ReleaseAll(); } catch { }
    }
}
