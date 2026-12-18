namespace InventoryAggregation.Api.Configuration;

/// <summary>
/// Settings for the upstream Inventory API, bound from the <c>InventoryApi</c> configuration section.
/// <see cref="BaseUrl"/> lives in appsettings.json. <see cref="ApiKey"/> is a secret: supply it through user-secrets
/// or the <c>InventoryApi__ApiKey</c> environment variable, never through a committed file.
/// </summary>
public sealed class InventoryApiOptions
{
    /// <summary>The configuration section these options are bound from.</summary>
    public const string SectionName = "InventoryApi";

    /// <summary>Gets or Sets the Base address of the Inventory API, e.g. <c>https://inventory.example.com/</c>.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Gets or Sets the secret sent with every upstream request. Never logged. Read per request (through <c>IOptionsMonitor</c>), so a
    /// rotated value in a reloadable configuration source takes effect without a restart.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Gets or Sets the HTTP header that carries <see cref="ApiKey"/>.</summary>
    public string ApiKeyHeaderName { get; set; } = "X-Api-Key";

    /// <summary>Gets or Sets the page size to request (the upstream accepts 1-25). The server's echoed page size is authoritative.</summary>
    public int PageSize { get; set; } = 25;

    /// <summary>Gets or Sets the maximum number of pages fetched in parallel. Tune to the upstream's real rate limits.</summary>
    public int MaxConcurrentRequests { get; set; } = 4;

    /// <summary>Gets or Sets the safety valve: refuse to walk more pages than this, whatever the upstream claims.</summary>
    public int MaxPages { get; set; } = 1000;

    /// <summary>Gets or Sets how many times one page is fetched when its <em>content</em> fails validation (HTTP retries are separate).</summary>
    public int MaxPageAttempts { get; set; } = 3;

    /// <summary>
    /// Gets or initialize hard deadline for retrieving the complete dataset: every page and every retry together. Without it the worst case is
    /// (pages x page attempts x HTTP retries x attempt timeout).
    /// </summary>
    public TimeSpan OverallTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Gets or Sets how long a successfully retrieved dataset is served as fresh. <see cref="TimeSpan.Zero"/> disables caching.</summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets or initialize how long past <see cref="CacheDuration"/> the last good dataset may still be served when a rebuild fails (stale-if-error).
    /// <see cref="TimeSpan.Zero"/> disables serving stale data: a failed rebuild then fails the request.
    /// </summary>
    public TimeSpan MaxStale { get; init; } = TimeSpan.Zero;

    /// <summary>
    /// Gets or Sets the cooldown after a failed rebuild (negative caching). While it runs, requests do not re-attempt the upstream: they receive the
    /// stale dataset when one is within <see cref="MaxStale"/>, and otherwise fail immediately with the same failure kind.
    /// <see cref="TimeSpan.Zero"/> disables the cooldown, so every request that needs a rebuild retries the upstream.
    /// </summary>
    public TimeSpan FailureRetryDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Gets or Sets HTTP-level resilience settings (retry, timeouts, circuit breaker).</summary>
    public InventoryApiResilienceOptions Resilience { get; set; } = new();

    /// <summary>
    /// Gets or initializes a value indicating whether <c>true</c>, conflicting duplicate records with the same identifier are resolved by keeping the one with the
    /// latest <c>lastUpdated</c> timestamp rather than failing the request.
    /// </summary>
    public bool AllowLenientDuplicates { get; init; }
}