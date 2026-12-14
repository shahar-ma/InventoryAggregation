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

    /// <summary>Base address of the Inventory API, e.g. <c>https://inventory.example.com/</c>.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Secret sent with every upstream request. Never logged. Read per request (through <c>IOptionsMonitor</c>), so a
    /// rotated value in a reloadable configuration source takes effect without a restart.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>HTTP header that carries <see cref="ApiKey"/>.</summary>
    public string ApiKeyHeaderName { get; set; } = "X-Api-Key";

    /// <summary>Page size to request (the upstream accepts 1-25). The server's echoed page size is authoritative.</summary>
    public int PageSize { get; set; } = 25;

    /// <summary>Maximum number of pages fetched in parallel. Tune to the upstream's real rate limits.</summary>
    public int MaxConcurrentRequests { get; set; } = 4;

    /// <summary>Safety valve: refuse to walk more pages than this, whatever the upstream claims.</summary>
    public int MaxPages { get; set; } = 1000;

    /// <summary>How many times one page is fetched when its <em>content</em> fails validation (HTTP retries are separate).</summary>
    public int MaxPageAttempts { get; set; } = 3;

    /// <summary>
    /// Hard deadline for retrieving the complete dataset: every page and every retry together. Without it the worst case is
    /// (pages x page attempts x HTTP retries x attempt timeout).
    /// </summary>
    public TimeSpan OverallTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>What to do when the same id arrives with different content. See <see cref="DuplicatePolicy"/>.</summary>
    public DuplicatePolicy DuplicateHandling { get; set; } = DuplicatePolicy.Fail;

    /// <summary>How long a successfully retrieved dataset is served as fresh. <see cref="TimeSpan.Zero"/> disables caching.</summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How long past <see cref="CacheDuration"/> the last good dataset may still be served when a rebuild fails (stale-if-error).
    /// <see cref="TimeSpan.Zero"/> disables serving stale data: a failed rebuild then fails the request.
    /// </summary>
    public TimeSpan MaxStale { get; init; } = TimeSpan.Zero;

    /// <summary>
    /// Load the dataset when the application starts and keep it fresh in the background, so no caller pays the cost of a cold
    /// cache. Has no effect while caching is disabled.
    /// </summary>
    public bool WarmUpEnabled { get; set; } = true;

    /// <summary>How often the background service refreshes the dataset. Must be shorter than <see cref="CacheDuration"/>.</summary>
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromMinutes(4);

    /// <summary>HTTP-level resilience settings (retry, timeouts, circuit breaker).</summary>
    public InventoryApiResilienceOptions Resilience { get; set; } = new();

    /// <summary>
    /// When <c>true</c>, conflicting duplicate records with the same identifier are resolved by keeping the one with the
    /// latest <c>lastUpdated</c> timestamp rather than failing the request.
    /// </summary>
    public bool AllowLenientDuplicates { get; init; }
}