using System.Text.Json;

namespace DeskInfo;

public sealed class AppSettings
{
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool TopMost { get; set; } = true;
    public List<string> GitHubUsers { get; set; } = [];
    public Dictionary<string, string[]> GitHubRepositories { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int GitHubIntervalSeconds { get; set; } = 10;

    /// <summary>Keep the window in the top-right corner of a monitor the mouse is not on.</summary>
    public bool FollowMouse { get; set; } = true;

    /// <summary>Polling interval. The endpoint is rate limited, so it is never polled faster than every 30 s.</summary>
    public int IntervalSeconds { get; set; } = DefaultIntervalSeconds;

    public const int DefaultIntervalSeconds = 180; // 3 minutes

    /// <summary>The old default, written into settings.json by earlier versions; upgraded to the new default on load.</summary>
    private const int LegacyDefaultIntervalSeconds = 60;

    private static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskInfo", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
                if (s.IntervalSeconds == LegacyDefaultIntervalSeconds) s.IntervalSeconds = DefaultIntervalSeconds;
                s.GitHubRepositories = new(s.GitHubRepositories ?? [], StringComparer.OrdinalIgnoreCase);
                return s;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
