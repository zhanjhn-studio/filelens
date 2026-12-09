using System.IO;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace filelens.Services;

/// <summary>
/// Decodes a small thumbnail for the file list. Photos are the point of this:
/// a wall of identical blue icons tells you nothing about a folder of images.
/// Non-image files deliberately return null so the row keeps its family glyph.
/// </summary>
public static class ThumbnailService
{
    /// <summary>Extensions worth a real thumbnail; everything else keeps its glyph.</summary>
    public static bool CanThumbnail(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is
            ".jpg" or ".jpeg" or ".jpe" or ".jfif" or ".png" or ".bmp"
            or ".gif" or ".webp" or ".tif" or ".tiff" or ".ico";

    /// <summary>
    /// Loads a thumbnail limited to <paramref name="edge"/> pixels wide.
    /// Returns null for anything that is not a readable image.
    /// </summary>
    public static async Task<BitmapImage?> LoadAsync(string path, int edge = 96)
    {
        if (!CanThumbnail(path)) return null;

        try
        {
            var bitmap = new BitmapImage
            {
                DecodePixelWidth = edge,
                DecodePixelType = DecodePixelType.Logical,
                CreateOptions = BitmapCreateOptions.IgnoreImageCache,
            };

            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenAsync(FileAccessMode.Read);
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch
        {
            // Broken, zero-byte or exotic file: the glyph is the fallback.
            return null;
        }
    }
}
