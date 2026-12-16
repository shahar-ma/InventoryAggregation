using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Api.Reporting;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace InventoryAggregation.Tests.Reporting;

/// <summary>
/// Failed rebuilds with no usable stale dataset (cold cache, or older than MaxStale) start a cooldown: requests fail fast with
/// the same failure kind instead of each calling the upstream again and queueing behind one another.
/// </summary>
public class ReportCacheFailureCooldownTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(30);

    private static (ReportCache Cache, FakeTimeProvider Clock) Create(TimeSpan failureRetryDelay, TimeSpan? maxStale = null)
    {
        var clock = new FakeTimeProvider(TestData.T0);
        var cache = new ReportCache(
            Options.Create(new InventoryApiOptions
            {
                CacheDuration = TimeSpan.FromMinutes(5),
                MaxStale = maxStale ?? TimeSpan.Zero,
                FailureRetryDelay = failureRetryDelay,
            }),
            clock,
            NullLogger<ReportCache>.Instance);
        return (cache, clock);
    }

    private static SanitizedInventoryBatch Batch(int minutes) =>
        new([], 0, 0, 0, [], TestData.T0.AddMinutes(minutes));

    [Fact]
    public async Task ColdCache_AfterAFailure_FailsFastWithTheSameKind_UntilTheCooldownElapses()
    {
        var (cache, clock) = Create(Delay);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> Failing(CancellationToken _)
        {
            calls++;
            throw new InventoryDataException(InventoryDataFailure.Timeout, "slow upstream");
        }

        var first = await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(Failing, Ct.Token));
        clock.Advance(Delay - TimeSpan.FromSeconds(1));
        var second = await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(Failing, Ct.Token));

        Assert.Equal(1, calls);                                        // the cooldown call never reached the upstream
        Assert.Equal(InventoryDataFailure.Timeout, first.Failure);
        Assert.Equal(InventoryDataFailure.Timeout, second.Failure);    // same kind, so the endpoint still answers 504

        clock.Advance(TimeSpan.FromSeconds(1));                        // cooldown over
        var recovered = await cache.GetOrCreateAsync(_ => Task.FromResult(Batch(1)), Ct.Token);

        Assert.False(recovered.IsStale);
        Assert.Equal(TestData.T0.AddMinutes(1), recovered.Batch.FetchedAtUtc);
    }

    [Fact]
    public async Task WithAZeroDelay_EveryRequestRetriesTheUpstream()
    {
        var (cache, _) = Create(TimeSpan.Zero);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> Failing(CancellationToken _)
        {
            calls++;
            throw new InventoryDataException(InventoryDataFailure.Unavailable, "down");
        }

        await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(Failing, Ct.Token));
        await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(Failing, Ct.Token));

        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task CallersQueuedBehindAFailingLeader_FailFastInsteadOfEachRebuilding()
    {
        var (cache, _) = Create(Delay);
        using var cacheLifetime = cache;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new int[1];

        async Task<SanitizedInventoryBatch> Failing(CancellationToken token)
        {
            Interlocked.Increment(ref calls[0]);
            started.TrySetResult();
            await release.Task.WaitAsync(token);
            throw new InventoryDataException(InventoryDataFailure.Unavailable, "down");
        }

        var leader = cache.GetOrCreateAsync(Failing, Ct.Token);
        await started.Task;                                            // the leader holds the gate
        var followers = Enumerable.Range(0, 3).Select(_ => cache.GetOrCreateAsync(Failing, Ct.Token)).ToArray();
        release.SetResult();

        var outcomes = await Task.WhenAll(
            followers.Prepend(leader).Select(call => Assert.ThrowsAsync<InventoryDataException>(() => call)));

        Assert.Equal(1, calls[0]);                                     // one rebuild attempt, not four
        Assert.All(outcomes, ex => Assert.Equal(InventoryDataFailure.Unavailable, ex.Failure));
    }

    [Fact]
    public async Task Cancellation_IsNotAFailure_AndStartsNoCooldown()
    {
        var (cache, _) = Create(Delay);
        using var cacheLifetime = cache;
        var calls = 0;

        Task<SanitizedInventoryBatch> Cancelled(CancellationToken _)
        {
            calls++;
            throw new OperationCanceledException();
        }

        await Assert.ThrowsAsync<OperationCanceledException>(() => cache.GetOrCreateAsync(Cancelled, Ct.Token));
        var result = await cache.GetOrCreateAsync(
            _ =>
            {
                calls++;
                return Task.FromResult(Batch(1));
            },
            Ct.Token);

        Assert.Equal(2, calls);                                        // the second call was allowed to rebuild
        Assert.False(result.IsStale);
    }

    [Fact]
    public async Task AFailureAfterMaxStaleHasPassed_IsRememberedToo()
    {
        var (cache, clock) = Create(Delay, maxStale: TimeSpan.FromMinutes(10));
        using var cacheLifetime = cache;
        await cache.GetOrCreateAsync(_ => Task.FromResult(Batch(0)), Ct.Token);

        clock.Advance(TimeSpan.FromMinutes(20));                       // 5 min fresh + 10 min stale are both over
        var calls = 0;
        Task<SanitizedInventoryBatch> Failing(CancellationToken _)
        {
            calls++;
            throw new InventoryDataException(InventoryDataFailure.InvalidResponse, "bad data");
        }

        var first = await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(Failing, Ct.Token));
        var second = await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(Failing, Ct.Token));

        Assert.Equal(1, calls);
        Assert.Equal(InventoryDataFailure.InvalidResponse, first.Failure);
        Assert.Equal(InventoryDataFailure.InvalidResponse, second.Failure);
    }
}
