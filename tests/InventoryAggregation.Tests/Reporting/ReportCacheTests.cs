using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Api.Reporting;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace InventoryAggregation.Tests.Reporting;

public class ReportCacheTests
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

    private static (ReportCache Cache, FakeTimeProvider Clock) Create(TimeSpan ttl)
    {
        var clock = new FakeTimeProvider(TestData.T0);
        var cache = new ReportCache(Options.Create(new InventoryApiOptions { CacheDuration = ttl }), clock, NullLogger<ReportCache>.Instance);
        return (cache, clock);
    }

    private static SanitizedInventoryBatch Batch(int minutes) =>
        new([], 0, 0, 0, [], TestData.T0.AddMinutes(minutes));

    [Fact]
    public async Task ServesTheCachedReport_WithinTheTtl()
    {
        var (cache, clock) = Create(Ttl);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> Factory(CancellationToken _) => Task.FromResult(Batch(++calls));

        var first = await cache.GetOrCreateAsync(Factory, Ct.Token);
        clock.Advance(Ttl - TimeSpan.FromSeconds(1));
        var second = await cache.GetOrCreateAsync(Factory, Ct.Token);

        Assert.Equal(1, calls);
        Assert.Same(first.Batch, second.Batch);
        Assert.False(first.IsStale);
        Assert.False(second.IsStale);
    }

    [Fact]
    public async Task RebuildsTheReport_OnceTheTtlHasElapsed()
    {
        var (cache, clock) = Create(Ttl);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> Factory(CancellationToken _) => Task.FromResult(Batch(++calls));

        var first = await cache.GetOrCreateAsync(Factory, Ct.Token);
        clock.Advance(Ttl);   // expiry is exclusive: at exactly the TTL the entry is stale
        var second = await cache.GetOrCreateAsync(Factory, Ct.Token);

        Assert.Equal(2, calls);
        Assert.NotSame(first.Batch, second.Batch);
    }

    [Fact]
    public async Task ZeroTtl_DisablesCaching()
    {
        var (cache, _) = Create(TimeSpan.Zero);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> Factory(CancellationToken _) => Task.FromResult(Batch(++calls));

        await cache.GetOrCreateAsync(Factory, Ct.Token);
        await cache.GetOrCreateAsync(Factory, Ct.Token);

        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task ConcurrentCallers_ShareASingleRebuild()
    {
        var (cache, _) = Create(Ttl);
        using var cacheLifetime = cache;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new int[1];

        async Task<SanitizedInventoryBatch> Factory(CancellationToken token)
        {
            Interlocked.Increment(ref calls[0]);
            started.TrySetResult();
            await release.Task.WaitAsync(token);
            return Batch(1);
        }

        var leader = cache.GetOrCreateAsync(Factory, Ct.Token);
        await started.Task;
        var followers = Enumerable.Range(0, 5).Select(_ => cache.GetOrCreateAsync(Factory, Ct.Token)).ToArray();
        release.SetResult();
        var results = await Task.WhenAll(followers.Append(leader));

        Assert.Equal(1, calls[0]);
        Assert.All(results, r => Assert.Same(results[0].Batch, r.Batch));
    }

    [Fact]
    public async Task ACallerWaitingForTheGate_CanBeCancelled()
    {
        var (cache, _) = Create(Ttl);
        using var cacheLifetime = cache;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<SanitizedInventoryBatch> Slow(CancellationToken token)
        {
            started.TrySetResult();
            await release.Task.WaitAsync(token);
            return Batch(1);
        }

        var leader = cache.GetOrCreateAsync(Slow, Ct.Token);
        await started.Task;

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await cache.AssertOperationCanceled(Batch(2), cts.Token);

        release.SetResult();
        await leader;
    }

    [Fact]
    public async Task Failures_AreNotCached_AndDoNotLeaveTheGateLocked()
    {
        var (cache, _) = Create(Ttl);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> Factory(CancellationToken _) =>
            ++calls == 1
                ? throw new InventoryDataException(InventoryDataFailure.Unavailable, "down")
                : Task.FromResult(Batch(calls));

        await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(Factory, Ct.Token));
        var recovered = await cache.GetOrCreateAsync(Factory, Ct.Token);

        Assert.Equal(2, calls);
        Assert.NotNull(recovered.Batch);
        Assert.False(recovered.IsStale);
    }

    [Fact]
    public async Task Dispose_ReleasesTheGate()
    {
        var (cache, _) = Create(Ttl);

        cache.Dispose();

        await cache.AssertDisposed(Batch(1));
    }

    [Fact]
    public async Task GetOrCreateAsync_WhenRefreshThrowsInventoryDataExceptionWithinMaxStale_ReturnsStaleBatch()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            ApiKey = "test-key",
            CacheDuration = TimeSpan.FromMinutes(5),
            MaxStale = TimeSpan.FromMinutes(10),
        });

        using var cache = new ReportCache(options, clock, NullLogger<ReportCache>.Instance);
        var initialBatch = new SanitizedInventoryBatch([], 1, 0, 0, [], clock.GetUtcNow());

        var first = await cache.GetOrCreateAsync(_ => Task.FromResult(initialBatch), TestContext.Current.CancellationToken);
        Assert.False(first.IsStale);

        // Advance past CacheDuration (5m) but within MaxStale (+10m)
        clock.Advance(TimeSpan.FromMinutes(7));

        var fallback = await cache.GetOrCreateAsync(
            _ => throw new InventoryDataException(InventoryDataFailure.Unavailable, "Upstream down"),
            TestContext.Current.CancellationToken);

        Assert.True(fallback.IsStale);
        Assert.Same(initialBatch, fallback.Batch);
    }

    [Fact]
    public async Task GetOrCreateAsync_WhenRefreshFailsAfterMaxStaleExceeded_PropagatesException()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            ApiKey = "test-key",
            CacheDuration = TimeSpan.FromMinutes(5),
            MaxStale = TimeSpan.FromMinutes(10),
        });

        using var cache = new ReportCache(options, clock, NullLogger<ReportCache>.Instance);
        var initialBatch = new SanitizedInventoryBatch([], 1, 0, 0, [], clock.GetUtcNow());

        await cache.GetOrCreateAsync(_ => Task.FromResult(initialBatch), TestContext.Current.CancellationToken);

        // Advance past CacheDuration + MaxStale (15m total)
        clock.Advance(TimeSpan.FromMinutes(20));

        await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(
            _ => throw new InventoryDataException(InventoryDataFailure.Unavailable, "Upstream down"),
            TestContext.Current.CancellationToken));
    }
}
