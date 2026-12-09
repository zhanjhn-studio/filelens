using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace filelens.Services;

/// <summary>
/// Small persisted preference record. Stored as JSON under
/// %LOCALAPPDATA%\FileLens\settings.json so the portable build keeps working
/// without writing next to the executable.
/// </summary>
public sealed class AppSettings
{
    public string? LastFolder { get; set; }
    public bool HasSeenWelcome { get; set; }
    public string Theme { get; set; } = "Default";
    public string ViewMode { get; set; } = "List";
    public string SortMode { get; set; } = "NameAscending";

    /// <summary>Folders the user pinned from the sidebar, newest first.</summary>
    public List<string> Favorites { get; set; } = new();

    /// <summary>Recently visited folders, newest first (bounded to 8).</summary>
    public List<string> RecentFolders { get; set; } = new();

    [JsonIgnore]
    private static string Folder
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(root, "FileLens");
        }
    }

    [JsonIgnore]
    private static string FilePath => Path.Combine(Folder, "settings.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
    };

    /// <summary>Loads the settings file, returning defaults when it is absent or unreadable.</summary>
    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, Options);
                if (loaded is not null) return loaded;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (JsonException) { }
        return new AppSettings();
    }

    /// <summary>Writes the settings file. Failures are silent by design.</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
