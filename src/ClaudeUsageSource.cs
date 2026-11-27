using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DeskInfo;

/// <summary>
/// Reads the Claude Code OAuth token from ~/.claude/.credentials.json and queries the
/// same usage endpoint that Claude Code's <c>/usage</c> command uses.
/// The credentials file is re-read on every call so token refreshes done by Claude Code are picked up.
/// The token is never refreshed or written back here, so Claude Code's own login is left untouched.
/// </summary>
public sealed class ClaudeUsageSource : IUsageSource
{
    private const string Endpoint = "https://api.anthropic.com/api/oauth/usage";
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static string CredentialsPath
    {
        get
        {
            var dir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (string.IsNullOrWhiteSpace(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
            return Path.Combine(dir, ".credentials.json");
        }
    }

    public async Task<UsageSnapshot> FetchAsync(CancellationToken ct)
    {
        var (token, plan, expiresAt) = ReadCredentials();
        if (expiresAt is { } exp && exp <= DateTimeOffset.UtcNow)
            throw new UsageException("OAuth 토큰이 만료되었습니다. Claude Code를 한 번 실행하면 갱신됩니다.");

        using var req = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("anthropic-beta", "oauth-2025-04-20");
        req.Headers.UserAgent.ParseAdd("DeskInfo/1.0");
        req.Headers.Accept.ParseAdd("application/json");

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        switch (resp.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
            case HttpStatusCode.Forbidden:
                throw new UsageException("인증 실패. Claude Code에서 다시 로그인(/login)하거나 한 번 실행해 토큰을 갱신하세요.");
            case HttpStatusCode.TooManyRequests:
                var retry = (int?)resp.Headers.RetryAfter?.Delta?.TotalSeconds;
                throw new UsageException("요청이 너무 잦습니다(429). 잠시 후 다시 시도합니다.", Math.Max(retry ?? 300, 60));
        }
        if (!resp.IsSuccessStatusCode)
            throw new UsageException($"서버 오류: HTTP {(int)resp.StatusCode}");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        return new UsageSnapshot(ParseWindow(root, "five_hour"), ParseWindow(root, "seven_day"), plan, DateTimeOffset.Now);
    }

    private static (string Token, string? Plan, DateTimeOffset? ExpiresAt) ReadCredentials()
    {
        var path = CredentialsPath;
        if (!File.Exists(path))
            throw new UsageException($"자격 증명 파일이 없습니다: {path}\nClaude Code에 로그인하세요.");

        // Claude Code may be rewriting the file at the same moment; open with shared access.
        string json;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var sr = new StreamReader(fs))
            json = sr.ReadToEnd();

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth) ||
            !oauth.TryGetProperty("accessToken", out var tokenEl) ||
            tokenEl.GetString() is not { Length: > 0 } token)
            throw new UsageException("자격 증명 파일에 claudeAiOauth.accessToken이 없습니다. Claude 구독 계정으로 로그인했는지 확인하세요.");

        string? plan = oauth.TryGetProperty("subscriptionType", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        DateTimeOffset? expires = oauth.TryGetProperty("expiresAt", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var ms)
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms)
            : null;
        return (token, plan, expires);
    }

    private static UsageWindow? ParseWindow(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object)
            return null;

        double? util = w.TryGetProperty("utilization", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : null;
        DateTimeOffset? resets = null;
        if (w.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt))
            resets = dt;
        return new UsageWindow(util, resets);
    }

    public void Dispose() => _http.Dispose();
}
