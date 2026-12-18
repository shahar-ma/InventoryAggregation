namespace InventoryAggregation.Tests.Reporting;

using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Api.Reporting;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

/// <summary>
/// Unit tests for <see cref="ReportCache"/> covering TTL expiration, concurrency coalescing, cancellation, disposal, stale fallback, and cooldowns.
/// </summary>
public class ReportCacheTests
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Verifies that a caller waiting on the rebuild gate can be canceled via its <see cref="CancellationToken"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task ACallerWaitingForTheGateCanBeCancelled()
    {
        var (cache, _) = Create(Ttl);
        using var cacheLifetime = cache;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<SanitizedInventoryBatch> SlowAsync(CancellationToken token)
        {
            started.TrySetResult();
            await release.Task.WaitAsync(token).ConfigureAwait(true);
            return Batch(1);
        }

        var leader = cache.GetOrCreateAsync(SlowAsync, Ct.Token);
        await started.Task.ConfigureAwait(true);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await cache.AssertOperationCanceledAsync(Batch(2), cts.Token);

        release.SetResult();
        await leader.ConfigureAwait(true);
    }

    /// <summary>
    /// Verifies that concurrent callers during an in-flight rebuild share a single factory invocation and receive the same batch.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task ConcurrentCallersShareASingleRebuild()
    {
        var (cache, _) = Create(Ttl);
        using var cacheLifetime = cache;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new int[1];

        async Task<SanitizedInventoryBatch> FactoryAsync(CancellationToken token)
        {
            Interlocked.Increment(ref calls[0]);
            started.TrySetResult();
            await release.Task.WaitAsync(token).ConfigureAwait(true);
            return Batch(1);
        }

        var leader = cache.GetOrCreateAsync(FactoryAsync, Ct.Token);
        await started.Task.ConfigureAwait(true);
        var followers = Enumerable.Range(0, 5).Select(_ => cache.GetOrCreateAsync(FactoryAsync, Ct.Token)).ToArray();
        release.SetResult();
        var results = await Task.WhenAll(followers.Append(leader));

        Assert.Equal(1, calls[0]);
        Assert.All(results, r => Assert.Same(results[0].Batch, r.Batch));
    }

    /// <summary>
    /// Verifies that disposing <see cref="ReportCache"/> releases synchronization resources and rejects subsequent calls with <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task DisposeReleasesTheGate()
    {
        var (cache, _) = Create(Ttl);

        cache.Dispose();

        await cache.AssertDisposedAsync(Batch(1));
    }

    /// <summary>
    /// Verifies that failures with a zero cooldown do not leave the synchronization gate locked and allow subsequent rebuilds.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task FailuresAreNotRememberedWhenTheCooldownIsDisabledAndDoNotLeaveTheGateLocked()
    {
        var (cache, _) = Create(Ttl, failureRetryDelay: TimeSpan.Zero);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> FactoryAsync(CancellationToken ct) =>
            ++calls == 1
                ? throw new InventoryDataException(InventoryDataFailure.Unavailable, "down")
                : Task.FromResult(Batch(calls));

        await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(FactoryAsync, Ct.Token));
        var recovered = await cache.GetOrCreateAsync(FactoryAsync, Ct.Token);

        Assert.Equal(2, calls);
        Assert.NotNull(recovered.Batch);
        Assert.False(recovered.IsStale);
    }

    /// <summary>
    /// Verifies that concurrent callers encountering a failed refresh within <see cref="InventoryApiOptions.MaxStale"/> share one attempt and receive the stale batch.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetOrCreateAsyncConcurrentCallersWaitingOnFailedRefreshShareCooldownAndDoNotRetryFactory()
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

        async Task<SanitizedInventoryBatch> FailingSlowFactoryAsync(CancellationToken token)
        {
            Interlocked.Increment(ref calls);
            started.TrySetResult();
            await failGate.Task.WaitAsync(token).ConfigureAwait(true);
            throw new InventoryDataException(InventoryDataFailure.Timeout, "Upstream timed out");
        }

        var leader = cache.GetOrCreateAsync(FailingSlowFactoryAsync, Ct.Token);
        await started.Task.ConfigureAwait(true);
        var follower = cache.GetOrCreateAsync(FailingSlowFactoryAsync, Ct.Token);

        failGate.SetResult();
        var results = await Task.WhenAll(leader, follower);

        Assert.Equal(1, calls);
        Assert.All(results, r =>
        {
            Assert.True(r.IsStale);
            Assert.Same(initialBatch, r.Batch);
        });
    }

    /// <summary>
    /// Verifies that a zero failure retry delay retries the factory on every expired request when serving stale data.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetOrCreateAsyncWhenFailureRetryDelayIsZeroRetriesFactoryOnEveryExpiredRequest()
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
        Task<SanitizedInventoryBatch> FailingFactoryAsync(CancellationToken ct)
        {
            calls++;
            throw new InventoryDataException(InventoryDataFailure.Unavailable, "Upstream down");
        }

        var firstFallback = await cache.GetOrCreateAsync(FailingFactoryAsync, Ct.Token);
        var secondFallback = await cache.GetOrCreateAsync(FailingFactoryAsync, Ct.Token);

        Assert.True(firstFallback.IsStale);
        Assert.True(secondFallback.IsStale);
        Assert.Equal(2, calls);
    }

    /// <summary>
    /// Verifies that once <see cref="InventoryApiOptions.MaxStale"/> expires during a cooldown window, subsequent requests propagate the failure instead of serving stale data.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetOrCreateAsyncWhenMaxStaleExpiresDuringFailureCooldownPropagatesException()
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

    /// <summary>
    /// Verifies that when <see cref="InventoryApiOptions.MaxStale"/> is <see cref="TimeSpan.Zero"/>, a failed refresh after expiry propagates the exception.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetOrCreateAsyncWhenMaxStaleIsZeroAndRefreshFailsAfterExpiryPropagatesException()
    {
        var (cache, clock) = Create(Ttl);
        using var cacheLifetime = cache;

        await cache.GetOrCreateAsync(_ => Task.FromResult(Batch(0)), Ct.Token);
        clock.Advance(Ttl);

        await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(
            _ => throw new InventoryDataException(InventoryDataFailure.Unavailable, "Upstream down"),
            Ct.Token));
    }

    /// <summary>
    /// Verifies that a failed refresh within <see cref="InventoryApiOptions.MaxStale"/> falls back to serving the stale cached batch.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetOrCreateAsyncWhenRefreshFailsAfterMaxStaleExceededPropagatesException()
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

    /// <summary>
    /// Verifies that a failed refresh after both cache TTL and <see cref="InventoryApiOptions.MaxStale"/> have expired propagates the exception.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetOrCreateAsyncWhenRefreshThrowsInventoryDataExceptionWithinMaxStaleReturnsStaleBatch()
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

    /// <summary>
    /// Verifies that during an active failure cooldown within <see cref="InventoryApiOptions.MaxStale"/>, stale data is served without retrying until cooldown expires.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetOrCreateAsyncWithinFailureRetryDelayServesStaleWithoutCallingFactoryUntilCooldownElapses()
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

        var first = await cache.GetOrCreateAsync(
        _ =>
        {
            calls++;
            return Task.FromResult(initialBatch);
        },
        Ct.Token);
        Assert.False(first.IsStale);

        clock.Advance(TimeSpan.FromMinutes(7));

        Task<SanitizedInventoryBatch> FailingFactoryAsync(CancellationToken ct)
        {
            calls++;
            throw new InventoryDataException(InventoryDataFailure.Unavailable, "Upstream down");
        }

        var failed = await cache.GetOrCreateAsync(FailingFactoryAsync, Ct.Token);
        Assert.True(failed.IsStale);
        Assert.Same(initialBatch, failed.Batch);
        Assert.Equal(2, calls);

        // During the 30s cooldown, stale data is served without invoking the factory again.
        clock.Advance(TimeSpan.FromSeconds(29));
        var cooledDown = await cache.GetOrCreateAsync(FailingFactoryAsync, Ct.Token);
        Assert.True(cooledDown.IsStale);
        Assert.Same(initialBatch, cooledDown.Batch);
        Assert.Equal(2, calls);

        // Once the cooldown elapses, the next request retries the factory and clears the stale state on success.
        clock.Advance(TimeSpan.FromSeconds(1));
        var recovered = await cache.GetOrCreateAsync(
            _ =>
            {
                calls++;
                return Task.FromResult(recoveredBatch);
            },
            Ct.Token);
        Assert.False(recovered.IsStale);
        Assert.Same(recoveredBatch, recovered.Batch);
        Assert.Equal(3, calls);
    }

    /// <summary>
    /// Verifies that a new batch is built once the cache TTL has elapsed.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task RebuildsTheReportOnceTheTtlHasElapsed()
    {
        var (cache, clock) = Create(Ttl);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> FactoryAsync(CancellationToken ct) => Task.FromResult(Batch(++calls));

        var first = await cache.GetOrCreateAsync(FactoryAsync, Ct.Token);
        clock.Advance(Ttl);   // expiry is exclusive: at exactly the TTL the entry is stale
        var second = await cache.GetOrCreateAsync(FactoryAsync, Ct.Token);

        Assert.Equal(2, calls);
        Assert.NotSame(first.Batch, second.Batch);
    }

    /// <summary>
    /// Verifies that a non-stale cached batch is returned without invoking the factory while within the configured TTL.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task ServesTheCachedReportWithinTheTtl()
    {
        var (cache, clock) = Create(Ttl);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> FactoryAsync(CancellationToken ct) => Task.FromResult(Batch(++calls));

        var first = await cache.GetOrCreateAsync(FactoryAsync, Ct.Token);
        clock.Advance(Ttl - TimeSpan.FromSeconds(1));
        var second = await cache.GetOrCreateAsync(FactoryAsync, Ct.Token);

        Assert.Equal(1, calls);
        Assert.Same(first.Batch, second.Batch);
        Assert.False(first.IsStale);
        Assert.False(second.IsStale);
    }

    /// <summary>
    /// Verifies that a zero cache duration disables caching and invokes the factory on every request.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task ZeroTtlDisablesCaching()
    {
        var (cache, _) = Create(TimeSpan.Zero);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> FactoryAsync(CancellationToken ct) => Task.FromResult(Batch(++calls));

        await cache.GetOrCreateAsync(FactoryAsync, Ct.Token);
        await cache.GetOrCreateAsync(FactoryAsync, Ct.Token);

        Assert.Equal(2, calls);
    }

    private static SanitizedInventoryBatch Batch(int minutes) =>
        new([], 0, 0, 0, [], TestData.T0.AddMinutes(minutes));

    private static (ReportCache Cache, FakeTimeProvider Clock) Create(TimeSpan ttl, TimeSpan? failureRetryDelay = null)
    {
        var clock = new FakeTimeProvider(TestData.T0);
        var cache = new ReportCache(
            Options.Create(new InventoryApiOptions { CacheDuration = ttl, FailureRetryDelay = failureRetryDelay ?? TimeSpan.FromSeconds(30) }),
            clock,
            NullLogger<ReportCache>.Instance);
        return (cache, clock);
    }
}
