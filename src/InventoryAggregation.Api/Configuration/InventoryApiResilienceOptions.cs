namespace InventoryAggregation.Api.Configuration;

/// <summary>HTTP-level resilience settings applied to the Inventory API client (read once at startup).</summary>
public sealed class InventoryApiResilienceOptions
{
    /// <summary>Gets or sets the amount of retries after the first attempt, for transient failures only (5xx, 408, 429, transport errors, attempt timeouts).</summary>
    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>Gets or sets the base delay of the exponential back-off. A <c>Retry-After</c> header from the upstream takes precedence.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Gets or sets a value indicating whether to randomise the back-off so many callers do not retry in lock-step.</summary>
    public bool UseJitter { get; set; } = true;

    /// <summary>Gets or sets the time limit for a single HTTP attempt, so one hung request cannot stall the whole retrieval.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets or sets the time limit for one logical call including all of its retries and any <c>Retry-After</c> waits.</summary>
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets or sets the share of failed calls (0-1] within the sampling window that opens the circuit.</summary>
    public double BreakerFailureRatio { get; set; } = 0.5;

    /// <summary>
    /// Gets or sets the amount of calls needed inside the sampling window before the breaker may open. One dataset walk is roughly ten calls, so 20 means
    /// the circuit opens only after sustained failure across about two walks, not on a single bad one.
    /// </summary>
    public int BreakerMinimumThroughput { get; set; } = 20;

    /// <summary>Gets or sets the length of the rolling window the breaker evaluates. Must be at least twice <see cref="AttemptTimeout"/>.</summary>
    public TimeSpan BreakerSamplingDuration { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Gets or sets how long the circuit stays open (failing fast) before a trial call is allowed.</summary>
    public TimeSpan BreakerBreakDuration { get; set; } = TimeSpan.FromSeconds(30);
}
