using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace DeskInfo;

/// <summary>
/// ChatGPT plan usage as Codex shows it (5-hour and weekly limits), using Codex CLI's ChatGPT login.
/// 1. Live: GET chatgpt.com/backend-api/wham/usage with the token in ~/.codex/auth.json (the endpoint Codex uses).
///    It is undocumented, so the response is parsed defensively and any mismatch falls through to step 2.
/// 2. Local: the newest "rate_limits" record Codex wrote into ~/.codex/sessions/**/*.jsonl. Always readable,
///    but only as fresh as the last Codex turn on this PC.
/// The token is never refreshed or written back, so Codex's own login is left untouched.
/// </summary>
public sealed class CodexUsageSource : IUsageSource
{
    private const string Endpoint = "https://chatgpt.com/backend-api/wham/usage";
    private const int MaxTailBytes = 4 * 1024 * 1024;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static string CodexHome
    {
        get
        {
            var dir = Environment.GetEnvironmentVariable("CODEX_HOME");
            return string.IsNullOrWhiteSpace(dir)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex")
                : dir;
        }
    }

    public async Task<UsageSnapshot> FetchAsync(CancellationToken ct)
    {
        string? liveProblem;
        try
        {
            var live = await FetchLiveAsync(ct).ConfigureAwait(false);
            if (live is not null) return live;
            liveProblem = "실시간 응답 형식을 알 수 없음";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or UsageException or IOException or UnauthorizedAccessException)
        {
            liveProblem = ex is TaskCanceledException ? "실시간 조회 시간 초과" : ex.Message;
        }

        var local = await Task.Run(ReadLatestLocal, ct).ConfigureAwait(false);
        if (local is not null) return local;
        throw new UsageException($"ChatGPT 사용량을 가져오지 못했습니다 ({liveProblem}). Codex에 ChatGPT 계정으로 로그인하고 한 번 사용해 보세요.");
    }

    // ---------- live ----------

    private async Task<UsageSnapshot?> FetchLiveAsync(CancellationToken ct)
    {
        var authPath = Path.Combine(CodexHome, "auth.json");
        if (!File.Exists(authPath)) throw new UsageException("Codex 로그인 정보(auth.json)가 없음");

        string? token, accountId;
        using (var doc = JsonDocument.Parse(ReadShared(authPath)))
        {
            if (!doc.RootElement.TryGetProperty("tokens", out var tokens) || tokens.ValueKind != JsonValueKind.Object)
                throw new UsageException("ChatGPT 로그인이 아님");
            token = Str(tokens, "access_token");
            accountId = Str(tokens, "account_id");
        }
        if (string.IsNullOrEmpty(token)) throw new UsageException("access_token 없음");

        using var req = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (!string.IsNullOrEmpty(accountId)) req.Headers.Add("ChatGPT-Account-Id", accountId);
        req.Headers.UserAgent.ParseAdd("DeskInfo/1.0");
        req.Headers.Accept.ParseAdd("application/json");

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UsageException("실시간 조회 인증 실패");
        if (!resp.IsSuccessStatusCode)
            throw new UsageException($"실시간 조회 HTTP {(int)resp.StatusCode}");

        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        if (!root.TryGetProperty("rate_limit", out var rl) || rl.ValueKind != JsonValueKind.Object)
            return null;

        var now = DateTimeOffset.Now;
        var session = ParseLiveWindow(rl, "primary_window", now);
        var week = ParseLiveWindow(rl, "secondary_window", now);
        if (session is null && week is null) return null;
        return new UsageSnapshot(session, week, Str(root, "plan_type"), now);
    }

    /// <summary>{ used_percent, limit_window_seconds, reset_at (unix s) | reset_after_seconds }</summary>
    private static UsageWindow? ParseLiveWindow(JsonElement rl, string name, DateTimeOffset now)
    {
        if (!rl.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
        var used = Num(w, "used_percent");
        if (used is null) return null;
        TimeSpan? length = Num(w, "limit_window_seconds") is { } sec and > 0 ? TimeSpan.FromSeconds(sec) : null;
        DateTimeOffset? resets = Num(w, "reset_at") is { } at and > 0
            ? DateTimeOffset.FromUnixTimeSeconds((long)at)
            : Num(w, "reset_after_seconds") is { } after ? now.AddSeconds(after) : null;
        return new UsageWindow(used, resets, length);
    }

    // ---------- local session logs ----------

    /// <summary>Finds the most recent rate_limits record among the most recently written session files.</summary>
    internal static UsageSnapshot? ReadLatestLocal()
    {
        var dir = Path.Combine(CodexHome, "sessions");
        if (!Directory.Exists(dir)) return null;

        var files = new DirectoryInfo(dir)
            .EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Take(5);

        UsageSnapshot? best = null;
        foreach (var f in files)
        {
            var snap = LastRecordIn(f.FullName);
            if (snap is not null && (best is null || snap.FetchedAt > best.FetchedAt))
                best = snap;
        }
        return best;
    }

    private static UsageSnapshot? LastRecordIn(string path)
    {
        string text;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, fs.Length - MaxTailBytes);
            fs.Seek(start, SeekOrigin.Begin);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            text = sr.ReadToEnd();
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }

        var lines = text.Split('\n');
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            var line = lines[i];
            if (!line.Contains("\"rate_limits\"", StringComparison.Ordinal)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (!root.TryGetProperty("payload", out var payload) ||
                    !payload.TryGetProperty("rate_limits", out var rl) || rl.ValueKind != JsonValueKind.Object)
                    continue;

                var now = DateTimeOffset.Now;
                var session = ParseLocalWindow(rl, "primary", now);
                var week = ParseLocalWindow(rl, "secondary", now);
                if (session is null && week is null) continue;

                var stamp = Str(root, "timestamp") is { } ts &&
                            DateTimeOffset.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
                    ? t
                    : new DateTimeOffset(File.GetLastWriteTimeUtc(path));
                return new UsageSnapshot(session, week, Str(rl, "plan_type"), stamp,
                    $"Codex 로컬 기록 {stamp.ToLocalTime().ToString("M/d HH:mm", CultureInfo.InvariantCulture)} 기준");
            }
            catch (JsonException)
            {
                // a partially written last line, or the tail cut through a line: keep looking
            }
        }
        return null;
    }

    /// <summary>{ used_percent, window_minutes, resets_at (unix s) }. A window that has reset since is shown as 0%.</summary>
    private static UsageWindow? ParseLocalWindow(JsonElement rl, string name, DateTimeOffset now)
    {
        if (!rl.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
        var used = Num(w, "used_percent");
        if (used is null) return null;
        TimeSpan? length = Num(w, "window_minutes") is { } min and > 0 ? TimeSpan.FromMinutes(min) : null;
        DateTimeOffset? resets = Num(w, "resets_at") is { } at and > 0 ? DateTimeOffset.FromUnixTimeSeconds((long)at) : null;

        // The record is a snapshot from the last Codex turn. If its window has reset since, nothing was used
        // in the new window yet (otherwise a newer record would exist), so 0% is correct.
        if (resets is { } r && r <= now) return new UsageWindow(0, null, length);
        return new UsageWindow(used, resets, length);
    }

    // ---------- helpers ----------

    private static string ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs);
        return sr.ReadToEnd();
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public void Dispose() => _http.Dispose();
}
