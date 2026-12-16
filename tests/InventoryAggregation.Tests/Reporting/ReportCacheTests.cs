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

    private static (ReportCache Cache, FakeTimeProvider Clock) Create(TimeSpan ttl, TimeSpan? failureRetryDelay = null)
    {
        var clock = new FakeTimeProvider(TestData.T0);
        var cache = new ReportCache(
            Options.Create(new InventoryApiOptions { CacheDuration = ttl, FailureRetryDelay = failureRetryDelay ?? TimeSpan.FromSeconds(30) }),
            clock,
            NullLogger<ReportCache>.Instance);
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
    public async Task Failures_AreNotRemembered_WhenTheCooldownIsDisabled_AndDoNotLeaveTheGateLocked()
    {
        var (cache, _) = Create(Ttl, failureRetryDelay: TimeSpan.Zero);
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

    [Fact]
    public async Task GetOrCreateAsync_WithinFailureRetryDelay_ServesStaleWithoutCallingFactory_UntilCooldownElapses()
    {
        var clock = new FakeTimeProvider(TestData.T0);
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            ApiKey = "test-key",
            CacheDuration = TimeSpan.FromMinutes(5),
            MaxStale = TimeSpan.FromMinutes(10),
            FailureRetryDelay = TimeSpan.FromSeconds(30),
        });

        using var cache = new ReportCache(options, clock, NullLogger<ReportCache>.Instance);
        var initialBatch = Batch(0);
        var recoveredBatch = Batch(8);
        var calls = 0;

        var first = await cache.GetOrCreateAsync(_ =>
        {
            calls++;
            return Task.FromResult(initialBatch);
        }, Ct.Token);
        Assert.False(first.IsStale);

        clock.Advance(TimeSpan.FromMinutes(7));

        Task<SanitizedInventoryBatch> FailingFactory(CancellationToken _)
        {
            calls++;
            throw new InventoryDataException(InventoryDataFailure.Unavailable, "Upstream down");
        }

        var failed = await cache.GetOrCreateAsync(FailingFactory, Ct.Token);
        Assert.True(failed.IsStale);
        Assert.Same(initialBatch, failed.Batch);
        Assert.Equal(2, calls);

        // During the 30s cooldown, stale data is served without invoking the factory again.
        clock.Advance(TimeSpan.FromSeconds(29));
        var cooledDown = await cache.GetOrCreateAsync(FailingFactory, Ct.Token);
        Assert.True(cooledDown.IsStale);
        Assert.Same(initialBatch, cooledDown.Batch);
        Assert.Equal(2, calls);

        // Once the cooldown elapses, the next request retries the factory and clears the stale state on success.
        clock.Advance(TimeSpan.FromSeconds(1));
        var recovered = await cache.GetOrCreateAsync(_ =>
        {
            calls++;
            return Task.FromResult(recoveredBatch);
        }, Ct.Token);
        Assert.False(recovered.IsStale);
        Assert.Same(recoveredBatch, recovered.Batch);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task GetOrCreateAsync_ConcurrentCallersWaitingOnFailedRefresh_ShareCooldownAndDoNotRetryFactory()
    {
        var clock = new FakeTimeProvider(TestData.T0);
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            ApiKey = "test-key",
            CacheDuration = TimeSpan.FromMinutes(5),
            MaxStale = TimeSpan.FromMinutes(10),
            FailureRetryDelay = TimeSpan.FromSeconds(30),
        });

        using var cache = new ReportCache(options, clock, NullLogger<ReportCache>.Instance);
        var initialBatch = Batch(0);
        await cache.GetOrCreateAsync(_ => Task.FromResult(initialBatch), Ct.Token);

        clock.Advance(TimeSpan.FromMinutes(7));

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;

        async Task<SanitizedInventoryBatch> FailingSlowFactory(CancellationToken token)
        {
            Interlocked.Increment(ref calls);
            started.TrySetResult();
            await failGate.Task.WaitAsync(token);
            throw new InventoryDataException(InventoryDataFailure.Timeout, "Upstream timed out");
        }

        var leader = cache.GetOrCreateAsync(FailingSlowFactory, Ct.Token);
        await started.Task;
        var follower = cache.GetOrCreateAsync(FailingSlowFactory, Ct.Token);

        failGate.SetResult();
        var results = await Task.WhenAll(leader, follower);

        Assert.Equal(1, calls);
        Assert.All(results, r =>
        {
            Assert.True(r.IsStale);
            Assert.Same(initialBatch, r.Batch);
        });
    }

    [Fact]
    public async Task GetOrCreateAsync_WhenFailureRetryDelayIsZero_RetriesFactoryOnEveryExpiredRequest()
    {
        var clock = new FakeTimeProvider(TestData.T0);
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            ApiKey = "test-key",
            CacheDuration = TimeSpan.FromMinutes(5),
            MaxStale = TimeSpan.FromMinutes(10),
            FailureRetryDelay = TimeSpan.Zero,
        });

        using var cache = new ReportCache(options, clock, NullLogger<ReportCache>.Instance);
        var initialBatch = Batch(0);
        await cache.GetOrCreateAsync(_ => Task.FromResult(initialBatch), Ct.Token);

        clock.Advance(TimeSpan.FromMinutes(7));

        var calls = 0;
        Task<SanitizedInventoryBatch> FailingFactory(CancellationToken _)
        {
            calls++;
            throw new InventoryDataException(InventoryDataFailure.Unavailable, "Upstream down");
        }

        var firstFallback = await cache.GetOrCreateAsync(FailingFactory, Ct.Token);
        var secondFallback = await cache.GetOrCreateAsync(FailingFactory, Ct.Token);

        Assert.True(firstFallback.IsStale);
        Assert.True(secondFallback.IsStale);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task GetOrCreateAsync_WhenMaxStaleExpiresDuringFailureCooldown_PropagatesException()
    {
        var clock = new FakeTimeProvider(TestData.T0);
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            ApiKey = "test-key",
            CacheDuration = TimeSpan.FromMinutes(5),
            MaxStale = TimeSpan.FromMinutes(10),
            FailureRetryDelay = TimeSpan.FromMinutes(2),
        });

        using var cache = new ReportCache(options, clock, NullLogger<ReportCache>.Instance);
        await cache.GetOrCreateAsync(_ => Task.FromResult(Batch(0)), Ct.Token);

        // 9m past CacheDuration (within MaxStale of 10m); failure sets RetryAfterUtc to +11m past expiry.
        clock.Advance(TimeSpan.FromMinutes(14));
        var fallback = await cache.GetOrCreateAsync(
            _ => throw new InventoryDataException(InventoryDataFailure.Unavailable, "Upstream down"),
            Ct.Token);
        Assert.True(fallback.IsStale);

        // Advance past MaxStale (+10m10s past expiry) while RetryAfterUtc (+11m) is still in the future.
        clock.Advance(TimeSpan.FromSeconds(70));
        await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(
            _ => throw new InventoryDataException(InventoryDataFailure.Unavailable, "Upstream down"),
            Ct.Token));
    }

    [Fact]
    public async Task GetOrCreateAsync_WhenMaxStaleIsZeroAndRefreshFailsAfterExpiry_PropagatesException()
    {
        var (cache, clock) = Create(Ttl);
        using var cacheLifetime = cache;

        await cache.GetOrCreateAsync(_ => Task.FromResult(Batch(0)), Ct.Token);
        clock.Advance(Ttl);

        await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(
            _ => throw new InventoryDataException(InventoryDataFailure.Unavailable, "Upstream down"),
            Ct.Token));
    }
}
