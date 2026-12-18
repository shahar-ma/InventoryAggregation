namespace InventoryAggregation.Api.Reporting;

using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Infrastructure;
using InventoryAggregation.Api.Inventory;
using Microsoft.Extensions.Options;

/// <summary>
/// Single-entry, single-flight cache for the report. The dataset is static, so rebuilding it (a dozen upstream calls) for
/// every inbound request would be wasteful, and N simultaneous callers must not trigger N simultaneous rebuilds. A failed
/// rebuild starts a cooldown (<see cref="InventoryApiOptions.FailureRetryDelay"/>): with a stale dataset to fall back to, that
/// dataset is served immediately; without one, requests fail fast with the same failure kind instead of each calling the upstream
/// again and queueing behind one another for up to <see cref="InventoryApiOptions.OverallTimeout"/> apiece. Cancellation is not a
/// failure and starts no cooldown. A <see cref="InventoryApiOptions.CacheDuration"/> of zero disables caching.
/// </summary>
/// <param name="options">Configuration controlling cache TTL (<see cref="InventoryApiOptions.CacheDuration"/>), stale fallback window (<see cref="InventoryApiOptions.MaxStale"/>), and failure cooldown (<see cref="InventoryApiOptions.FailureRetryDelay"/>).</param>
/// <param name="clock">The time provider used to evaluate cache expiration, staleness age, and failure cooldown.</param>
/// <param name="logger">The logger used to record upstream refresh failures when falling back to stale data.</param>
public sealed class ReportCache(IOptions<InventoryApiOptions> options, TimeProvider clock, ILogger<ReportCache> logger) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile Entry? entry;
    private volatile FailureEntry? failure;

    /// <summary>Releases the semaphore used to coordinate report creation.</summary>
    public void Dispose() => gate.Dispose();

    /// <summary>Returns a fresh cached report or builds and caches one report for concurrent callers.</summary>
    /// <param name="factory">Creates a report when no fresh cached report is available.</param>
    /// <param name="cancellationToken">Cancels waiting for the cache or building the report.</param>
    /// <returns>The cached or newly created report.</returns>
    /// <exception cref="InventoryDataException">The rebuild failed with no usable stale dataset, or a recent such failure is still cooling down.</exception>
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

        ThrowIfCoolingDown();

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (TryGetAvailable(out var available))
            {
                return available;
            }

            // Callers that queued behind a leader that has since failed must not each repeat the failing rebuild.
            ThrowIfCoolingDown();

            try
            {
                var batch = await factory(cancellationToken);

                var ttl = options.Value.CacheDuration;
                if (ttl > TimeSpan.Zero)
                {
                    entry = new Entry(batch, clock.GetUtcNow() + ttl);
                }

                return new CacheLookupResult(batch, IsStale: false);
            }
            catch (InventoryDataException ex) when (TryGetStale(out var staleEntry, out var now))
            {
                var retryDelay = options.Value.FailureRetryDelay;
                if (retryDelay > TimeSpan.Zero)
                {
                    entry = staleEntry with { RetryAfterUtc = now + retryDelay };
                }

                logger.LogGetOrCreateReportFailure(ex.Failure, staleEntry.Batch.FetchedAtUtc, ex);
                return new CacheLookupResult(staleEntry.Batch, IsStale: true);
            }
            catch (InventoryDataException ex)
            {
                // No usable stale dataset (cold cache, or older than MaxStale): remember the failure so the next callers fail fast.
                RememberFailure(ex);
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private bool IsWithinMaxStale(Entry entry, DateTimeOffset now)
    {
        var maxStale = options.Value.MaxStale;
        return maxStale > TimeSpan.Zero && now - entry.ExpiresAt <= maxStale;
    }

    private void RememberFailure(InventoryDataException exception)
    {
        var retryDelay = options.Value.FailureRetryDelay;
        if (retryDelay > TimeSpan.Zero)
        {
            failure = new FailureEntry(exception.Failure, clock.GetUtcNow() + retryDelay);
        }
    }

    private void ThrowIfCoolingDown()
    {
        var currentFailure = this.failure;
        if (currentFailure is not null && currentFailure.RetryAfterUtc > clock.GetUtcNow())
        {
            throw new InventoryDataException(
                currentFailure.Failure,
                "The inventory source failed recently; not retrying until the failure cooldown elapses.");
        }
    }

    private bool TryGetAvailable(out CacheLookupResult result)
    {
        var item = this.entry;
        if (item is not null)
        {
            var now = clock.GetUtcNow();
            if (item.ExpiresAt > now)
            {
                result = new CacheLookupResult(item.Batch, IsStale: false);
                return true;
            }

            if (item.RetryAfterUtc > now && IsWithinMaxStale(item, now))
            {
                result = new CacheLookupResult(item.Batch, IsStale: true);
                return true;
            }
        }

        result = default!;
        return false;
    }

    private bool TryGetStale(out Entry entry, out DateTimeOffset now)
    {
        var current = this.entry;
        now = clock.GetUtcNow();
        if (current is not null && IsWithinMaxStale(current, now))
        {
            entry = current;
            return true;
        }

        entry = null!;
        return false;
    }

    private sealed record Entry(SanitizedInventoryBatch Batch, DateTimeOffset ExpiresAt, DateTimeOffset RetryAfterUtc = default);

    /// <summary>A recent failed rebuild with no usable stale dataset; requests fail fast with the same failure kind until the retry time.</summary>
    private sealed record FailureEntry(InventoryDataFailure Failure, DateTimeOffset RetryAfterUtc);
}
