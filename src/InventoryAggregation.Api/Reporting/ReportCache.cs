using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Infrastructure;
using InventoryAggregation.Api.Inventory;
using Microsoft.Extensions.Options;

namespace InventoryAggregation.Api.Reporting;

/// <summary>
/// Single-entry, single-flight cache for the report. The dataset is static, so rebuilding it (a dozen upstream calls) for
/// every inbound request would be wasteful, and N simultaneous callers must not trigger N simultaneous rebuilds. Failures
/// without a stale fallback are never cached; when falling back to stale data, <see cref="InventoryApiOptions.FailureRetryDelay"/>
/// applies a cooldown before retrying the upstream. A <see cref="InventoryApiOptions.CacheDuration"/> of zero disables caching.
/// </summary>
/// <param name="options">Configuration controlling cache TTL (<see cref="InventoryApiOptions.CacheDuration"/>), stale fallback window (<see cref="InventoryApiOptions.MaxStale"/>), and failure cooldown (<see cref="InventoryApiOptions.FailureRetryDelay"/>).</param>
/// <param name="clock">The time provider used to evaluate cache expiration, staleness age, and failure cooldown.</param>
/// <param name="logger">The logger used to record upstream refresh failures when falling back to stale data.</param> 
public sealed class ReportCache(IOptions<InventoryApiOptions> options, TimeProvider clock, ILogger<ReportCache> logger) : IDisposable
{
    private sealed record Entry(SanitizedInventoryBatch Batch, DateTimeOffset ExpiresAt, DateTimeOffset RetryAfterUtc = default);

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
        if (TryGetAvailable(out var cached))
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (TryGetAvailable(out var available))
            {
                return available;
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
            catch (InventoryDataException ex) when (TryGetStale(out var staleEntry, out var now))
            {
                var retryDelay = options.Value.FailureRetryDelay;
                if (retryDelay > TimeSpan.Zero)
                {
                    _entry = staleEntry with { RetryAfterUtc = now + retryDelay };
                }

                logger.LogGetOrCreateReportFailure(ex.Failure, staleEntry.Batch.FetchedAtUtc, ex);
                return new CacheLookupResult(staleEntry.Batch, IsStale: true);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool TryGetAvailable(out CacheLookupResult result)
    {
        var entry = _entry;
        if (entry is not null)
        {
            var now = clock.GetUtcNow();
            if (entry.ExpiresAt > now)
            {
                result = new CacheLookupResult(entry.Batch, IsStale: false);
                return true;
            }

            if (entry.RetryAfterUtc > now && IsWithinMaxStale(entry, now))
            {
                result = new CacheLookupResult(entry.Batch, IsStale: true);
                return true;
            }
        }

        result = default!;
        return false;
    }

    private bool TryGetStale(out Entry entry, out DateTimeOffset now)
    {
        var current = _entry;
        now = clock.GetUtcNow();
        if (current is not null && IsWithinMaxStale(current, now))
        {
            entry = current;
            return true;
        }

        entry = null!;
        return false;
    }

    private bool IsWithinMaxStale(Entry entry, DateTimeOffset now)
    {
        var maxStale = options.Value.MaxStale;
        return maxStale > TimeSpan.Zero && now - entry.ExpiresAt <= maxStale;
    }
}
