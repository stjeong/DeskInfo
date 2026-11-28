using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DeskInfo;

internal static class GitHubActionsSource
{
    private static readonly HttpClient Client = new()
    {
        BaseAddress = new Uri("https://api.github.com/"),
        Timeout = TimeSpan.FromSeconds(20),
    };
    private static readonly Lazy<Task<string?>> CliToken = new(ReadCliTokenAsync);
    private static long _rateLimitResetUnix;

    private static async Task<string?> GetTokenAsync(CancellationToken cancellationToken)
    {
        var token = Environment.GetEnvironmentVariable("GH_TOKEN")?.Trim();
        if (string.IsNullOrEmpty(token))
            token = Environment.GetEnvironmentVariable("GITHUB_TOKEN")?.Trim();
        if (string.IsNullOrEmpty(token))
            token = await CliToken.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        return token;
    }

    public static async Task<IReadOnlyList<string>> ListRepositoriesAsync(string login, CancellationToken cancellationToken)
    {
        var token = await GetTokenAsync(cancellationToken).ConfigureAwait(false);
        var repositoriesPath = $"users/{Uri.EscapeDataString(login)}/repos?type=owner";
        if (!string.IsNullOrWhiteSpace(token))
        {
            using var account = await GetAsync("user", token, cancellationToken).ConfigureAwait(false);
            if (string.Equals(account.RootElement.GetProperty("login").GetString(), login, StringComparison.OrdinalIgnoreCase))
                repositoriesPath = "user/repos?affiliation=owner&visibility=all";
        }

        const int pageSize = 100;
        var names = new List<string>();
        for (int page = 1; ; page++)
        {
            using var repositories = await GetAsync(
                $"{repositoriesPath}&per_page={pageSize}&page={page}", token, cancellationToken).ConfigureAwait(false);
            foreach (var repo in repositories.RootElement.EnumerateArray())
            {
                if (repo.TryGetProperty("disabled", out var disabled) && disabled.GetBoolean()) continue;
                if (repo.GetProperty("name").GetString() is { Length: > 0 } name)
                    names.Add(name);
            }
            if (repositories.RootElement.GetArrayLength() < pageSize)
                return names.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    public static async Task<int> CountInProgressAsync(
        string login, IReadOnlyList<string> repositories, CancellationToken cancellationToken)
    {
        if (repositories.Count == 0) return 0;
        var token = await GetTokenAsync(cancellationToken).ConfigureAwait(false);
        var owner = Uri.EscapeDataString(login);
        int total = 0;
        foreach (var name in repositories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var runs = await GetAsync(
                $"repos/{owner}/{Uri.EscapeDataString(name)}/actions/runs?status=in_progress&per_page=1",
                token, cancellationToken).ConfigureAwait(false);
            total += runs.RootElement.GetProperty("total_count").GetInt32();
        }
        return total;
    }

    private static async Task<JsonDocument> GetAsync(string path, string? token, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var resetUnix = Interlocked.Read(ref _rateLimitResetUnix);
        if (resetUnix > now.ToUnixTimeSeconds())
            throw RateLimitError(resetUnix, now);

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.UserAgent.ParseAdd("DeskInfo");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await Client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            bool exhausted = response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining)
                && remaining.FirstOrDefault() == "0";
            var retryAfter = response.Headers.RetryAfter;
            if (exhausted || retryAfter is not null || response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                now = DateTimeOffset.UtcNow;
                var resetAt = retryAfter?.Date ?? now.Add(retryAfter?.Delta ?? TimeSpan.FromMinutes(1));
                if (exhausted && response.Headers.TryGetValues("X-RateLimit-Reset", out var resets) &&
                    long.TryParse(resets.FirstOrDefault(), out var primaryReset) &&
                    primaryReset > resetAt.ToUnixTimeSeconds() && primaryReset <= now.AddHours(1).ToUnixTimeSeconds())
                    resetAt = DateTimeOffset.FromUnixTimeSeconds(primaryReset);
                resetUnix = resetAt.ToUnixTimeSeconds();
                Interlocked.Exchange(ref _rateLimitResetUnix, resetUnix);
                throw RateLimitError(resetUnix, now);
            }
        }
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static UsageException RateLimitError(long resetUnix, DateTimeOffset now) =>
        new("API 요청 한도", (int)Math.Clamp(resetUnix - now.ToUnixTimeSeconds() + 1, 1, int.MaxValue));

    private static async Task<string?> ReadCliTokenAsync()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("gh", "auth token --hostname github.com")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null) return null;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var errors = process.StandardError.ReadToEndAsync(timeout.Token);
                await Task.WhenAll(output, errors, process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
                return process.ExitCode == 0 ? (await output.ConfigureAwait(false)).Trim() : null;
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill();
                return null;
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
