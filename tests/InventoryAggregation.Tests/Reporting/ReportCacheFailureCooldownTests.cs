namespace InventoryAggregation.Tests.Reporting;

using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Api.Reporting;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit.Sdk;

/// <summary>
/// Failed rebuilds with no usable stale dataset (cold cache, or older than MaxStale) start a cooldown: requests fail fast with
/// the same failure kind instead of each calling the upstream again and queueing behind one another.
/// </summary>
public class ReportCacheFailureCooldownTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Verifies that a rebuild failure after both cache TTL and <c>MaxStale</c> have elapsed also enters failure cooldown.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task AFailureAfterMaxStaleHasPassedIsRememberedToo()
    {
        var (cache, clock) = Create(Delay, maxStale: TimeSpan.FromMinutes(10));
        using var cacheLifetime = cache;
        await cache.GetOrCreateAsync(_ => Task.FromResult(Batch(0)), Ct.Token);

        clock.Advance(TimeSpan.FromMinutes(20));                       // 5 min fresh + 10 min stale are both over
        var calls = 0;
        Task<SanitizedInventoryBatch> FailingAsync(CancellationToken ct)
        {
            calls++;
            throw new InventoryDataException(InventoryDataFailure.InvalidResponse, "bad data");
        }

        var first = await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(FailingAsync, Ct.Token));
        var second = await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(FailingAsync, Ct.Token));

        Assert.Equal(1, calls);
        Assert.Equal(InventoryDataFailure.InvalidResponse, first.Failure);
        Assert.Equal(InventoryDataFailure.InvalidResponse, second.Failure);
    }

    /// <summary>
    /// Verifies that concurrent callers waiting behind a failing rebuild fail fast with the same failure kind without extra upstream calls.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task CallersQueuedBehindAFailingLeaderFailFastInsteadOfEachRebuilding()
    {
        var (cache, _) = Create(Delay);
        using var cacheLifetime = cache;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new int[1];

        async Task<SanitizedInventoryBatch> FailingAsync(CancellationToken token)
        {
            Interlocked.Increment(ref calls[0]);
            started.TrySetResult();
            await release.Task.WaitAsync(token).ConfigureAwait(true);
            throw new InventoryDataException(InventoryDataFailure.Unavailable, "down");
        }

        var leader = cache.GetOrCreateAsync(FailingAsync, Ct.Token);
        await started.Task.ConfigureAwait(true);                                            // the leader holds the gate
        var followers = Enumerable.Range(0, 3).Select(_ => cache.GetOrCreateAsync(FailingAsync, Ct.Token)).ToArray();
        release.SetResult();

        var outcomes = await Task.WhenAll(
            followers.Prepend(leader).Select(CaptureAsync));

        Assert.Equal(1, calls[0]);                                     // one rebuild attempt, not four
        Assert.All(outcomes, ex => Assert.Equal(InventoryDataFailure.Unavailable, ex.Failure));
    }

    /// <summary>
    /// Verifies that <see cref="OperationCanceledException"/> is not recorded as a rebuild failure and does not trigger cooldown.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task CancellationIsNotAFailureAndStartsNoCooldown()
    {
        var (cache, _) = Create(Delay);
        using var cacheLifetime = cache;
        var calls = 0;

        Task<SanitizedInventoryBatch> CancelledAsync(CancellationToken ct)
        {
            calls++;
            throw new OperationCanceledException();
        }

        await Assert.ThrowsAsync<OperationCanceledException>(() => cache.GetOrCreateAsync(CancelledAsync, Ct.Token));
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

    /// <summary>
    /// Verifies that <c>CaptureAsync</c> fails the test when the awaited task completes without throwing.
    /// </summary>
    /// <remarks>
    /// A completed task is passed in, so <c>CaptureAsync</c> reaches its failure path without involving the cache.
    /// The expected exception type is the one <c>Assert.Fail</c> throws.
    /// </remarks>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Fact]
    public async Task CaptureAsyncFailsWhenNoExceptionIsThrown()
    {
        await Assert.ThrowsAsync<FailException>(() => CaptureAsync(Task.CompletedTask));
    }

    /// <summary>
    /// Verifies that a cold-cache failure repeats the same failure kind during cooldown and allows a rebuild once the delay elapses.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task ColdCacheAfterAFailureFailsFastWithTheSameKindUntilTheCooldownElapses()
    {
        var (cache, clock) = Create(Delay);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> FailingAsync(CancellationToken ct)
        {
            calls++;
            throw new InventoryDataException(InventoryDataFailure.Timeout, "slow upstream");
        }

        var first = await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(FailingAsync, Ct.Token));
        clock.Advance(Delay - TimeSpan.FromSeconds(1));
        var second = await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(FailingAsync, Ct.Token));

        Assert.Equal(1, calls);                                        // the cooldown call never reached the upstream
        Assert.Equal(InventoryDataFailure.Timeout, first.Failure);
        Assert.Equal(InventoryDataFailure.Timeout, second.Failure);    // same kind, so the endpoint still answers 504

        clock.Advance(TimeSpan.FromSeconds(1));                        // cooldown over
        var recovered = await cache.GetOrCreateAsync(_ => Task.FromResult(Batch(1)), Ct.Token);

        Assert.False(recovered.IsStale);
        Assert.Equal(TestData.T0.AddMinutes(1), recovered.Batch.FetchedAtUtc);
    }

    /// <summary>
    /// Verifies that setting <see cref="InventoryApiOptions.FailureRetryDelay"/> to <see cref="TimeSpan.Zero"/> retries the factory on every failed call.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task WithAZeroDelayEveryRequestRetriesTheUpstream()
    {
        var (cache, _) = Create(TimeSpan.Zero);
        using var cacheLifetime = cache;
        var calls = 0;
        Task<SanitizedInventoryBatch> FailingAsync(CancellationToken ct)
        {
            calls++;
            throw new InventoryDataException(InventoryDataFailure.Unavailable, "down");
        }

        await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(FailingAsync, Ct.Token));
        await Assert.ThrowsAsync<InventoryDataException>(() => cache.GetOrCreateAsync(FailingAsync, Ct.Token));

        Assert.Equal(2, calls);
    }

    private static SanitizedInventoryBatch Batch(int minutes) =>
        new([], 0, 0, 0, [], TestData.T0.AddMinutes(minutes));

    /// <summary>
    /// Awaits the supplied task and returns the <see cref="InventoryDataException"/> it throws.
    /// </summary>
    /// <param name="task">The task expected to fault with an <see cref="InventoryDataException"/>.</param>
    /// <returns>
    /// The exception thrown by <paramref name="task"/>.
    /// Fails the test if the task completes without throwing.
    /// </returns>
    /// <remarks>
    /// Tasks passed to this method must be started before the call so that the test can control their ordering.
    /// The awaited task is intentionally awaited here, which is why VSTHRD003 is suppressed at the call site.
    /// </remarks>
    private static async Task<InventoryDataException> CaptureAsync(Task task)
    {
        try
        {
#pragma warning disable VSTHRD003 // The tasks are started before release is signaled; awaiting them is intentional.
            await task.ConfigureAwait(true);
#pragma warning restore VSTHRD003
        }
        catch (InventoryDataException ex)
        {
            return ex;
        }

        Assert.Fail("Expected InventoryDataException was not thrown.");
        return null;
    }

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
}
