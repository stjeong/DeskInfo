namespace DeskInfo;

/// <summary>
/// One rate-limit window: utilization in percent (0–100), when it resets, and how long the window is
/// (null = use the panel's default length).
/// </summary>
public sealed record UsageWindow(double? Utilization, DateTimeOffset? ResetsAt, TimeSpan? Length = null);

/// <param name="Session">The short window (5 hours).</param>
/// <param name="Week">The weekly window.</param>
/// <param name="Source">Where the numbers came from when it is not a live query, e.g. "로컬 기록 12:04 기준".</param>
public sealed record UsageSnapshot(UsageWindow? Session, UsageWindow? Week, string? Plan, DateTimeOffset FetchedAt, string? Source = null);

public sealed class UsageException(string message, int? retryAfterSeconds = null) : Exception(message)
{
    public int? RetryAfterSeconds { get; } = retryAfterSeconds;
}

/// <summary>A service whose plan usage is shown as one panel (Claude, ChatGPT, …).</summary>
public interface IUsageSource : IDisposable
{
    Task<UsageSnapshot> FetchAsync(CancellationToken ct);
}
