using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;

namespace filelens.Models;

/// <summary>A single entry shown in the file list / grid.</summary>
public sealed class FileItem : Observable
{
    public string Name { get; }
    public string FullPath { get; }
    public bool IsDirectory { get; }
    public long Size { get; }
    public DateTimeOffset Modified { get; }
    public string Extension { get; }
    public FileTypeInfo Type { get; }

    public string SizeText => IsDirectory ? "文件夹" : FormatSize(Size);
    public string ModifiedText => Modified.LocalDateTime.ToString("yyyy/MM/dd HH:mm");
    public string KindText => IsDirectory ? "文件夹" : Type.Label;
    public string Glyph => Type.Glyph;
    public string Accent => Type.Accent;

    /// <summary>
    /// The accent as a real colour, so a template can tint a background while
    /// the glyph itself stays fully saturated.
    /// </summary>
    public Windows.UI.Color AccentColor
    {
        get
        {
            var hex = (Type.Accent ?? "").TrimStart('#');
            if (hex.Length == 6)
            {
                try
                {
                    return Windows.UI.Color.FromArgb(255,
                        Convert.ToByte(hex[..2], 16),
                        Convert.ToByte(hex[2..4], 16),
                        Convert.ToByte(hex[4..6], 16));
                }
                catch { }
            }
            return Windows.UI.Color.FromArgb(255, 122, 135, 148);
        }
    }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    private Microsoft.UI.Xaml.Media.Imaging.BitmapImage? _thumbnail;
    /// <summary>Lazily filled by the thumbnail service (BitmapImage / software bitmap).</summary>
    public Microsoft.UI.Xaml.Media.Imaging.BitmapImage? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (Set(ref _thumbnail, value))
            {
                OnPropertyChanged(nameof(HasThumbnail));
                OnPropertyChanged(nameof(ThumbnailVisibility));
                OnPropertyChanged(nameof(GlyphVisibility));
            }
        }
    }

    private bool _thumbnailRequested;

    /// <summary>True once a load has been attempted, so we never loop on failures.</summary>
    public bool ThumbnailRequested
    {
        get => _thumbnailRequested;
        set => Set(ref _thumbnailRequested, value);
    }

    public bool HasThumbnail => _thumbnail is not null;

    /// <summary>Ready-made visibilities so the template needs no converter.</summary>
    public Visibility ThumbnailVisibility =>
        _thumbnail is null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility GlyphVisibility =>
        _thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

    private bool _isFavorite;
    public bool IsFavorite
    {
        get => _isFavorite;
        set => Set(ref _isFavorite, value);
    }

    /// <summary>Metadata rows for the detail panel, filled on demand.</summary>
    public ObservableCollection<MetadataRow> Metadata { get; } = new();

    public FileItem(string name, string fullPath, bool isDirectory, long size,
        DateTimeOffset modified, FileTypeInfo type)
    {
        Name = name;
        FullPath = fullPath;
        IsDirectory = isDirectory;
        Size = size;
        Modified = modified;
        Extension = isDirectory ? "" : Path.GetExtension(name);
        Type = type;
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double v = bytes;
        string[] units = ["KB", "MB", "GB", "TB"];
        int i = -1;
        do { v /= 1024; i++; } while (v >= 1024 && i < units.Length - 1);
        return $"{v:0.#} {units[i]}";
    }
}

public sealed record MetadataRow(string Label, string Value);
