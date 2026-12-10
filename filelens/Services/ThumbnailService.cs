using System.IO;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace filelens.Services;

/// <summary>
/// Decodes a small thumbnail for the file list. Photos are the point of this:
/// a wall of identical blue icons tells you nothing about a folder of images.
/// Non-image files deliberately return null so the row keeps its family glyph.
/// </summary>
/// <remarks>
/// Split into read and decode halves because <see cref="BitmapImage"/> is a
/// XAML object with UI-thread affinity: the (slow) file read can be done in
/// parallel on any thread, while the decode must happen on the UI thread.
/// </remarks>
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
    /// <remarks>Must be awaited on the UI thread.</remarks>
    public static async Task<BitmapImage?> LoadAsync(string path, int edge = 96)
    {
        var bytes = await ReadBytesAsync(path);
        return bytes is null ? null : Decode(bytes, edge);
    }

    /// <summary>
    /// Reads the raw file bytes. Safe to call from any thread; this is the part
    /// worth parallelising because it is dominated by I/O, not by XAML.
    /// </summary>
    public static async Task<byte[]?> ReadBytesAsync(string path)
    {
        if (!CanThumbnail(path)) return null;

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var stream = await file.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > int.MaxValue) return null;

            var bytes = new byte[stream.Size];
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch
        {
            // Broken, zero-byte or locked file: the glyph is the fallback.
            return null;
        }
    }

    /// <summary>
    /// Turns already-read bytes into a thumbnail. Must run on the UI thread,
    /// because <see cref="BitmapImage"/> cannot be created elsewhere.
    /// </summary>
    public static BitmapImage? Decode(byte[] bytes, int edge = 96)
    {
        try
        {
            var bitmap = new BitmapImage
            {
                DecodePixelWidth = edge,
                DecodePixelType = DecodePixelType.Physical,
                CreateOptions = BitmapCreateOptions.IgnoreImageCache,
            };

            using var stream = new MemoryStream(bytes, writable: false);
            bitmap.SetSource(stream.AsRandomAccessStream());
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
