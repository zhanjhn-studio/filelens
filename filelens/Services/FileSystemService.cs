using System.IO;
using filelens.Models;

namespace filelens.Services;

/// <summary>
/// All disk access goes through here so the ViewModel stays testable and the
/// UI never touches the file system directly.
/// </summary>
public sealed class FileSystemService
{
    public IReadOnlyList<FileLocation> GetQuickLocations()
    {
        var list = new List<FileLocation>
        {
            new("主页", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "\uE80F", "位置"),
            new("桌面", Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "\uE7F4", "位置"),
            new("下载", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), "\uE896", "位置"),
            new("文档", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "\uE8A5", "位置"),
            new("图片", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "\uEB9F", "位置"),
            new("视频", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "\uE714", "位置"),
            new("音乐", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "\uEC4F", "位置"),
        };

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
        {
            list.Add(new FileLocation($"本地磁盘 ({drive.Name.TrimEnd('\\')})", drive.RootDirectory.FullName, "\uEDA2", "磁盘"));
        }
        return list.Where(l => !string.IsNullOrEmpty(l.Path) && Directory.Exists(l.Path)).ToList();
    }

    /// <summary>Lists one directory. Never throws on access errors — returns what it can.</summary>
    public async Task<IReadOnlyList<FileItem>> ListDirectoryAsync(string path)
    {
        return await Task.Run(() =>
        {
            var result = new List<FileItem>();
            try
            {
                var di = new DirectoryInfo(path);
                foreach (var d in di.EnumerateDirectories())
                {
                    if (d.Attributes.HasFlag(FileAttributes.Hidden) ||
                        d.Attributes.HasFlag(FileAttributes.System)) continue;
                    result.Add(ToItem(d.Name, d.FullName, true, 0, d.LastWriteTimeUtc));
                }
                foreach (var f in di.EnumerateFiles())
                {
                    if (f.Attributes.HasFlag(FileAttributes.Hidden) ||
                        f.Attributes.HasFlag(FileAttributes.System)) continue;
                    result.Add(ToItem(f.Name, f.FullName, false, f.Length, f.LastWriteTimeUtc));
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (DirectoryNotFoundException) { }
            catch (IOException) { }

            return result
                .OrderByDescending(x => x.IsDirectory)
                .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        });
    }

    /// <summary>Recursive name search under a directory, bounded to avoid runaway scans.</summary>
    public async Task<IReadOnlyList<FileItem>> SearchAsync(string root, string query, int maxResults = 500)
    {
        return await Task.Run(() =>
        {
            var result = new List<FileItem>();
            if (string.IsNullOrWhiteSpace(query)) return result;
            try
            {
                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
                    ReturnSpecialDirectories = false,
                };
                foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", options))
                {
                    if (f.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Add(ToItem(f.Name, f.FullName, false, f.Length, f.LastWriteTimeUtc));
                        if (result.Count >= maxResults) break;
                    }
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (DirectoryNotFoundException) { }
            catch (IOException) { }
            return result;
        });
    }

    public IReadOnlyList<MetadataRow> ReadMetadata(FileItem item)
    {
        var rows = new List<MetadataRow>
        {
            new("名称", item.Name),
            new("位置", Path.GetDirectoryName(item.FullPath) ?? ""),
            new("类型", item.KindText),
            new("修改时间", item.Modified.LocalDateTime.ToString("yyyy/MM/dd HH:mm:ss")),
        };
        if (!item.IsDirectory) rows.Add(new("大小", $"{item.Size:N0} 字节 ({item.SizeText})"));

        try
        {
            if (item.IsDirectory)
            {
                var di = new DirectoryInfo(item.FullPath);
                // One enumeration, not two: on a network share or a large
                // folder each pass costs a full round trip.
                int folders = 0, files = 0;
                foreach (var entry in di.EnumerateFileSystemInfos())
                {
                    if (entry is DirectoryInfo) folders++;
                    else files++;
                }
                rows.Add(new("子文件夹", folders.ToString()));
                rows.Add(new("文件数", files.ToString()));
            }
            else
            {
                var fi = new FileInfo(item.FullPath);
                rows.Add(new("创建时间", fi.CreationTime.ToString("yyyy/MM/dd HH:mm:ss")));
                rows.Add(new("扩展名", string.IsNullOrEmpty(item.Extension) ? "无" : item.Extension));
                rows.Add(new("只读", fi.IsReadOnly ? "是" : "否"));
                rows.Add(new("属性", fi.Attributes.ToString()));
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return rows;
    }

    public static FileItem ToItem(string name, string fullPath, bool isDir, long size, DateTime lastWriteUtc) =>
        new(name, fullPath, isDir, size,
            new DateTimeOffset(lastWriteUtc > DateTime.MinValue ? lastWriteUtc : DateTime.UtcNow, TimeSpan.Zero),
            FileTypeRegistry.Resolve(fullPath, isDir));
}
