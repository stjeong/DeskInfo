using System.Text.Json;

namespace DeskInfo;

public sealed class AppSettings
{
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool TopMost { get; set; } = true;

    /// <summary>Keep the window in the top-right corner of a monitor the mouse is not on.</summary>
    public bool FollowMouse { get; set; } = true;

    /// <summary>Dark colours instead of light ones.</summary>
    public bool DarkTheme { get; set; }

    /// <summary>Names of the service panels ("claude", "chatgpt", "asana", "syncthing", "programs") collapsed with the triangle next to their name.</summary>
    public List<string> CollapsedPanels { get; set; } = [];

    /// <summary>Processes listed under "Programs" (<c>--add-program</c>); kept across restarts while they run.</summary>
    public List<ProgramEntry> Programs { get; set; } = [];

    /// <summary>Order of the sections, top to bottom, as rearranged by dragging their titles. Missing names keep the default order.</summary>
    public List<string> SectionOrder { get; set; } = [];

    /// <summary>Where TinyExplorer.exe was last seen running; used to open syncthing folders when it is not running.</summary>
    public string? TinyExplorerPath { get; set; }

    /// <summary>Asana personal access token, DPAPI-encrypted for the current Windows user (base64).</summary>
    public string? AsanaTokenProtected { get; set; }

    /// <summary>Polling interval. The endpoint is rate limited, so it is never polled faster than every 30 s.</summary>
    public int IntervalSeconds { get; set; } = DefaultIntervalSeconds;

    public const int DefaultIntervalSeconds = 180; // 3 minutes

    /// <summary>The old default, written into settings.json by earlier versions; upgraded to the new default on load.</summary>
    private const int LegacyDefaultIntervalSeconds = 60;

    /// <summary>
    /// Set from the DESKINFO_PROFILE environment variable (letters and digits): a separate settings folder and
    /// instance, so a test copy can run next to the DeskInfo in daily use without touching it.
    /// </summary>
    public static string? Profile { get; } =
        Environment.GetEnvironmentVariable("DESKINFO_PROFILE") is { Length: > 0 and <= 32 } p && p.All(char.IsAsciiLetterOrDigit) ? p : null;

    internal static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskInfo",
            Profile is null ? "settings.json" : Path.Combine("profiles", Profile, "settings.json"));

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
                if (s.IntervalSeconds == LegacyDefaultIntervalSeconds) s.IntervalSeconds = DefaultIntervalSeconds;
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
