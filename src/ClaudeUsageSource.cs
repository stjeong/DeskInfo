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
        return new UsageSnapshot(ParseWindow(root, "five_hour"), ParseWindow(root, "seven_day"), plan, DateTimeOffset.Now,
            Extras: ParseExtras(root));
    }

    // ---------- plan details (Max) ----------
    // The endpoint is undocumented: every field below is optional and read defensively, so a change in the
    // response only hides the extra lines instead of breaking the main numbers.

    /// <summary>Per-model weekly limits, this week's usage by surface, and extra usage; null when none is present.</summary>
    private static UsageExtras? ParseExtras(JsonElement root)
    {
        var scoped = new List<ScopedLimit>();

        // "limits": [{ kind: "weekly_scoped", percent_precise, resets_at, scope: { model: { display_name } } }, …]
        if (root.TryGetProperty("limits", out var limits) && limits.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in limits.EnumerateArray())
            {
                if (l.ValueKind != JsonValueKind.Object || Str(l, "kind") != "weekly_scoped") continue;
                var name = ScopeName(l);
                var percent = Num(l, "percent_precise") ?? Num(l, "percent");
                if (name is null || percent is null) continue;
                scoped.Add(new ScopedLimit(name, new UsageWindow(percent, Time(l, "resets_at"))));
            }
        }
        // Older per-model fields, used only when "limits" did not already name the model.
        foreach (var (field, name) in new[] { ("seven_day_opus", "Opus"), ("seven_day_sonnet", "Sonnet") })
        {
            if (scoped.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
            if (ParseWindow(root, field) is { Utilization: not null } w) scoped.Add(new ScopedLimit(name, w));
        }

        // "seven_day_breakdown": { rows: [{ display_name, percent, percent_of_limit }, …] }
        var breakdown = new List<UsageShare>();
        if (root.TryGetProperty("seven_day_breakdown", out var bd) && bd.ValueKind == JsonValueKind.Object &&
            bd.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in rows.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Object || Str(r, "display_name") is not { Length: > 0 } name) continue;
                breakdown.Add(new UsageShare(name, Num(r, "percent_of_limit") ?? 0, Num(r, "percent") ?? 0));
            }
        }

        var extra = ParseSpend(root) ?? ParseExtraUsage(root);
        return scoped.Count == 0 && breakdown.Count == 0 && extra is null ? null : new UsageExtras(scoped, breakdown, extra);
    }

    private static string? ScopeName(JsonElement limit)
    {
        if (!limit.TryGetProperty("scope", out var scope) || scope.ValueKind != JsonValueKind.Object) return null;
        foreach (var key in new[] { "model", "surface" })
        {
            if (!scope.TryGetProperty(key, out var v)) continue;
            if (v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) return s;
            if (v.ValueKind == JsonValueKind.Object && (Str(v, "display_name") ?? Str(v, "id")) is { Length: > 0 } n) return n;
        }
        return null;
    }

    /// <summary>"spend": { enabled, used: { amount_minor, currency, exponent }, limit, percent }</summary>
    private static ExtraUsage? ParseSpend(JsonElement root)
    {
        if (!root.TryGetProperty("spend", out var spend) || spend.ValueKind != JsonValueKind.Object ||
            !(spend.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True) ||
            Money(spend, "used") is not { } used)
            return null;
        var limit = Money(spend, "limit") ?? Money(spend, "cap");
        return new ExtraUsage(used.Amount, limit?.Amount, used.Currency, Num(spend, "percent"));
    }

    /// <summary>"extra_usage": { is_enabled, used_credits, monthly_limit, currency, decimal_places, utilization }</summary>
    private static ExtraUsage? ParseExtraUsage(JsonElement root)
    {
        if (!root.TryGetProperty("extra_usage", out var x) || x.ValueKind != JsonValueKind.Object ||
            !(x.TryGetProperty("is_enabled", out var en) && en.ValueKind == JsonValueKind.True) ||
            Num(x, "used_credits") is not { } used)
            return null;
        // Amounts are in minor units when decimal_places is given (e.g. cents with 2).
        var scale = Num(x, "decimal_places") is { } dp and >= 0 and <= 6 ? (decimal)Math.Pow(10, dp) : 1m;
        decimal? limit = Num(x, "monthly_limit") is { } l ? (decimal)l / scale : null;
        return new ExtraUsage((decimal)used / scale, limit, Str(x, "currency") ?? "USD", Num(x, "utilization"));
    }

    /// <summary>{ amount_minor, currency, exponent } → amount in major units.</summary>
    private static (decimal Amount, string Currency)? Money(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var m) || m.ValueKind != JsonValueKind.Object ||
            Num(m, "amount_minor") is not { } minor)
            return null;
        var exp = Num(m, "exponent") is { } e and >= 0 and <= 6 ? (int)e : 2;
        return ((decimal)minor / (decimal)Math.Pow(10, exp), Str(m, "currency") ?? "USD");
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static DateTimeOffset? Time(JsonElement e, string name) =>
        Str(e, name) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
            ? t : null;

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
        // rateLimitTier such as "default_claude_max_5x" tells the Max size: "max" → "max 5x".
        if (plan is not null && oauth.TryGetProperty("rateLimitTier", out var tier) && tier.ValueKind == JsonValueKind.String &&
            System.Text.RegularExpressions.Regex.Match(tier.GetString() ?? "", @"_(\d+x)$") is { Success: true } m &&
            !plan.Contains(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
            plan = $"{plan} {m.Groups[1].Value}";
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
