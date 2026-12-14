using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Infrastructure;
using InventoryAggregation.Api.Inventory;
using Microsoft.Extensions.Options;

namespace InventoryAggregation.Api.Reporting;

/// <summary>
/// Single-entry, single-flight cache for the report. The dataset is static, so rebuilding it (a dozen upstream calls) for
/// every inbound request would be wasteful, and N simultaneous callers must not trigger N simultaneous rebuilds. Failures
/// are never cached. A <see cref="InventoryApiOptions.CacheDuration"/> of zero disables caching.
/// </summary>
/// <param name="options">Configuration controlling cache TTL (<see cref="InventoryApiOptions.CacheDuration"/>) and stale fallback window (<see cref="InventoryApiOptions.MaxStale"/>).</param>
/// <param name="clock">The time provider used to evaluate cache expiration and staleness age.</param>
/// <param name="logger">The logger used to record upstream refresh failures when falling back to stale data.</param> 
public sealed class ReportCache(IOptions<InventoryApiOptions> options, TimeProvider clock, ILogger<ReportCache> logger) : IDisposable
{
    private sealed record Entry(SanitizedInventoryBatch Batch, DateTimeOffset ExpiresAt);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Entry? _entry;

    /// <summary>Releases the semaphore used to coordinate report creation.</summary>
    public void Dispose() => _gate.Dispose();

    /// <summary>Returns a fresh cached report or builds and caches one report for concurrent callers.</summary>
    /// <param name="factory">Creates a report when no fresh cached report is available.</param>
    /// <param name="cancellationToken">Cancels waiting for the cache or building the report.</param>
    /// <returns>The cached or newly created report.</returns>
    /// <exception cref="ObjectDisposedException">The current instance has already been disposed.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled via <paramref name="cancellationToken"/>.</exception>
    public async Task<CacheLookupResult> GetOrCreateAsync(
        Func<CancellationToken, Task<SanitizedInventoryBatch>> factory,
        CancellationToken cancellationToken)
    {
        if (GetFresh() is { } cached)
        {
            return new CacheLookupResult(cached, IsStale: false);
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (GetFresh() is { } rebuilt)
            {
                return new CacheLookupResult(rebuilt, IsStale: false);
            }

            try
            {
                var batch = await factory(cancellationToken);

                var ttl = options.Value.CacheDuration;
                if (ttl > TimeSpan.Zero)
                {
                    _entry = new Entry(batch, clock.GetUtcNow() + ttl);
                }

                return new CacheLookupResult(batch, IsStale: false);
            }
            catch (InventoryDataException ex) when (TryGetStale(out var staleBatch))
            {
                logger.LogGetOrCreateReportFailure(ex.Failure, staleBatch.FetchedAtUtc, ex);
                return new CacheLookupResult(staleBatch, IsStale: true);
            }
        }
        finally
        {
            _gate.Release();
        }
    }
    private SanitizedInventoryBatch? GetFresh()
    {
        var entry = _entry;
        return entry is not null && entry.ExpiresAt > clock.GetUtcNow() ? entry.Batch : null;
    }

    private bool TryGetStale(out SanitizedInventoryBatch batch)
    {
        var entry = _entry;
        var maxStale = options.Value.MaxStale;

        if (entry is not null && maxStale > TimeSpan.Zero)
        {
            var agePastExpiry = clock.GetUtcNow() - entry.ExpiresAt;
            if (agePastExpiry <= maxStale)
            {
                batch = entry.Batch;
                return true;
            }
        }

        batch = null!;
        return false;
    }
}
