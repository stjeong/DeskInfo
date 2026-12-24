using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Xml.Linq;

namespace DeskInfo;

/// <summary>One Syncthing folder and why it is not "최신 상태" (up to date), if it is not.</summary>
/// <param name="Problem">null when the folder is up to date; otherwise the state shown in the Syncthing GUI.</param>
/// <param name="Errors">Per-file sync errors ("path: error"), at most a few.</param>
/// <param name="ErrorCount">Total number of per-file errors, which may exceed <see cref="Errors"/>.</param>
/// <param name="Path">The folder on this machine (a leading <c>~</c> expanded), or null when the config has none.</param>
internal sealed record SyncthingFolder(string Label, string? Problem, IReadOnlyList<string> Errors, int ErrorCount,
    string? Path = null)
{
    public bool UpToDate => Problem is null;
}

internal sealed record SyncthingSnapshot(IReadOnlyList<SyncthingFolder> Folders, DateTimeOffset FetchedAt)
{
    public int UpToDateCount => Folders.Count(f => f.UpToDate);
}

/// <summary>
/// Reads folder states from the local Syncthing REST API. The GUI address and API key come from Syncthing's
/// config.xml (%LOCALAPPDATA%\Syncthing, or STHOMEDIR / STCONFDIR), or from STGUIADDRESS / STGUIAPIKEY.
/// A folder counts as up to date exactly when the Syncthing GUI would show "최신 상태" (Up to Date).
/// </summary>
internal sealed class SyncthingSource : IDisposable
{
    private const int MaxErrorsPerFolder = 5;
    private readonly HttpClient _http = new(new HttpClientHandler
    {
        // Syncthing's GUI certificate is self-signed; the API is only ever queried on this machine.
        ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
    })
    { Timeout = TimeSpan.FromSeconds(10) };

    /// <summary>The config file, or null when Syncthing does not seem to be installed for this user.</summary>
    public static string? ConfigPath
    {
        get
        {
            foreach (var dir in new[]
            {
                Environment.GetEnvironmentVariable("STCONFDIR"),
                Environment.GetEnvironmentVariable("STHOMEDIR"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Syncthing"),
            })
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var path = Path.Combine(dir, "config.xml");
                if (File.Exists(path)) return path;
            }
            return null;
        }
    }

    public static bool IsInstalled =>
        ConfigPath is not null || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("STGUIAPIKEY"));

    public async Task<SyncthingSnapshot> FetchAsync(CancellationToken ct)
    {
        var (baseUri, apiKey) = ReadConnection();

        using var folders = await GetAsync(baseUri, apiKey, "rest/config/folders", ct).ConfigureAwait(false);
        var list = folders.RootElement.EnumerateArray()
            .Select(f => (Id: Str(f, "id") ?? "", Label: Str(f, "label"), Paused: Bool(f, "paused"), Path: LocalPath(Str(f, "path")),
                          Devices: f.TryGetProperty("devices", out var d) && d.ValueKind == JsonValueKind.Array ? d.GetArrayLength() : 0))
            .Where(f => f.Id.Length > 0)
            .ToList();

        var results = await Task.WhenAll(list.Select(async f =>
        {
            var label = string.IsNullOrWhiteSpace(f.Label) ? f.Id : f.Label!;
            if (f.Paused) return new SyncthingFolder(label, "일시 중지됨", [], 0, f.Path);

            using var status = await GetAsync(baseUri, apiKey, $"rest/db/status?folder={Uri.EscapeDataString(f.Id)}", ct)
                .ConfigureAwait(false);
            var problem = Problem(status.RootElement, f.Devices);
            if (problem is null) return new SyncthingFolder(label, null, [], 0, f.Path);

            var (errors, count) = await ReadErrorsAsync(baseUri, apiKey, f.Id, ct).ConfigureAwait(false);
            return new SyncthingFolder(label, problem, errors, count, f.Path);
        })).ConfigureAwait(false);

        return new SyncthingSnapshot(results.OrderBy(f => f.Label, StringComparer.CurrentCultureIgnoreCase).ToList(),
            DateTimeOffset.Now);
    }

    /// <summary>Syncthing expands a leading <c>~</c> to the home folder; so does this.</summary>
    private static string? LocalPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        path = path.Trim();
        if (path == "~" || path.StartsWith("~/") || path.StartsWith("~\\"))
            path = System.IO.Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[1..].TrimStart('/', '\\'));
        return path;
    }

    /// <summary>Mirrors the Syncthing GUI's folder status; null means "최신 상태".</summary>
    private static string? Problem(JsonElement s, int devices)
    {
        var state = Str(s, "state") ?? "";
        switch (state)
        {
            case "error":
                return Str(s, "error") is { Length: > 0 } e ? $"중지됨 — {e}" : "중지됨";
            case "idle":
                break;
            case "": return "알 수 없음";
            case "scanning": return "검사 중";
            case "scan-waiting": return "검사 대기 중";
            case "syncing": return $"동기화 중 · {Num(s, "needTotalItems")}개 항목 남음";
            case "sync-waiting": return "동기화 대기 중";
            case "sync-preparing": return "동기화 준비 중";
            case "cleaning": return "정리 중";
            case "clean-waiting": return "정리 대기 중";
            default: return state;
        }
        if (Num(s, "pullErrors") is > 0 and var failed) return $"실패한 항목 {failed}개";
        if (Num(s, "needTotalItems") is > 0 and var need) return $"동기화되지 않음 · {need}개 항목";
        if (Num(s, "receiveOnlyTotalItems") is > 0 and var local) return $"로컬 변경 사항 {local}개";
        if (devices <= 1) return "공유 안 됨"; // the folder's device list includes this device
        if (Str(s, "watchError") is { Length: > 0 } w) return $"변경 감시 실패 — {w}";
        return null;
    }

    private async Task<(IReadOnlyList<string> Errors, int Count)> ReadErrorsAsync(Uri baseUri, string apiKey, string id,
        CancellationToken ct)
    {
        try
        {
            using var doc = await GetAsync(baseUri, apiKey, $"rest/folder/errors?folder={Uri.EscapeDataString(id)}", ct)
                .ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("errors", out var errors) || errors.ValueKind != JsonValueKind.Array)
                return ([], 0);
            var lines = errors.EnumerateArray()
                .Take(MaxErrorsPerFolder)
                .Select(e => $"{Str(e, "path")}: {Str(e, "error")}")
                .ToList();
            return (lines, errors.GetArrayLength());
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or UsageException)
        {
            return ([], 0); // the folder state alone is still worth showing
        }
    }

    private async Task<JsonDocument> GetAsync(Uri baseUri, string apiKey, string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, path));
        req.Headers.Add("X-API-Key", apiKey);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UsageException("API 키가 맞지 않습니다");
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
    }

    /// <summary>Address of the Syncthing web GUI (without the API key).</summary>
    /// <exception cref="UsageException">The configuration cannot be read or has no usable address.</exception>
    public static Uri GuiAddress => ReadGui().BaseUri;

    private static (Uri BaseUri, string ApiKey) ReadConnection()
    {
        var (uri, apiKey) = ReadGui();
        return string.IsNullOrWhiteSpace(apiKey) ? throw new UsageException("API 키가 없습니다") : (uri, apiKey.Trim());
    }

    /// <summary>GUI base address and API key; the config file is re-read each time so changes are picked up.</summary>
    private static (Uri BaseUri, string? ApiKey) ReadGui()
    {
        string? address = Environment.GetEnvironmentVariable("STGUIADDRESS");
        string? apiKey = Environment.GetEnvironmentVariable("STGUIAPIKEY");
        bool tls = false;

        if (ConfigPath is { } path)
        {
            XElement? gui;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                gui = XDocument.Load(fs).Root?.Element("gui");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                throw new UsageException("설정 파일을 읽을 수 없습니다");
            }
            if (gui is not null)
            {
                if (string.IsNullOrWhiteSpace(address)) address = gui.Element("address")?.Value;
                if (string.IsNullOrWhiteSpace(apiKey)) apiKey = gui.Element("apikey")?.Value;
                tls = string.Equals((string?)gui.Attribute("tls"), "true", StringComparison.OrdinalIgnoreCase);
            }
        }

        address = string.IsNullOrWhiteSpace(address) ? "127.0.0.1:8384" : address.Trim();
        if (address.StartsWith("unix", StringComparison.OrdinalIgnoreCase))
            throw new UsageException("유닉스 소켓 주소는 지원하지 않습니다");
        if (!address.Contains("://")) address = (tls ? "https://" : "http://") + address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new UsageException("GUI 주소가 올바르지 않습니다");

        // A GUI listening on every interface is still reached through the loopback address.
        var host = uri.Host is "0.0.0.0" or "[::]" or "::" or "" ? "127.0.0.1" : uri.Host;
        var builder = new UriBuilder(uri.Scheme, host, uri.Port, uri.AbsolutePath.TrimEnd('/') + "/");
        return (builder.Uri, apiKey);
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : null;

    private static long Num(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetInt64(out var n) ? n : 0;

    private static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public void Dispose() => _http.Dispose();
}
