namespace DeskInfo;

/// <summary>
/// One rate-limit window: utilization in percent (0–100), when it resets, and how long the window is
/// (null = use the panel's default length).
/// </summary>
public sealed record UsageWindow(double? Utilization, DateTimeOffset? ResetsAt, TimeSpan? Length = null);

/// <param name="Session">The short window (5 hours).</param>
/// <param name="Week">The weekly window.</param>
/// <param name="Source">Where the numbers came from when it is not a live query, e.g. "로컬 기록 12:04 기준".</param>
/// <param name="Extras">Plan-specific details (Claude Max: per-model weekly limits, usage by surface, extra usage).</param>
public sealed record UsageSnapshot(UsageWindow? Session, UsageWindow? Week, string? Plan, DateTimeOffset FetchedAt,
    string? Source = null, UsageExtras? Extras = null);

/// <summary>A weekly limit that applies to one model only, e.g. "Fable".</summary>
public sealed record ScopedLimit(string Name, UsageWindow Window);

/// <summary>One surface's part of this week's usage. Percent is of the weekly limit (0–100).</summary>
public sealed record UsageShare(string Name, double PercentOfLimit, double PercentOfUsage);

/// <summary>Usage credits that keep working after the plan limits are reached. Amounts are in Currency.</summary>
public sealed record ExtraUsage(decimal Used, decimal? Limit, string Currency, double? Percent);

/// <param name="Scoped">Per-model weekly limits.</param>
/// <param name="Breakdown">This week's usage split by surface (Claude Code, Chats, …).</param>
/// <param name="Extra">Extra usage (credits), or null when it is not turned on.</param>
public sealed record UsageExtras(IReadOnlyList<ScopedLimit> Scoped, IReadOnlyList<UsageShare> Breakdown, ExtraUsage? Extra);

public sealed class UsageException(string message, int? retryAfterSeconds = null) : Exception(message)
{
    public int? RetryAfterSeconds { get; } = retryAfterSeconds;
}

/// <summary>A service whose plan usage is shown as one panel (Claude, ChatGPT, …).</summary>
public interface IUsageSource : IDisposable
{
    Task<UsageSnapshot> FetchAsync(CancellationToken ct);
}
