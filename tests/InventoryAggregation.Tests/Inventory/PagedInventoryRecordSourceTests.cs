namespace InventoryAggregation.Tests.Inventory;

using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

/// <summary>
/// Unit tests for <see cref="PagedInventoryRecordSource"/> covering pagination, deduplication, validation, timeouts, and cancellation.
/// </summary>
public class PagedInventoryRecordSourceTests
{
    private static readonly Dictionary<string, InventoryPage> InconsistentFirstPages =
    new()
    {
        ["wrong-page"] = TestData.DatasetPage(60, 25, 2),
        ["negative-records"] = TestData.Page(1, 25, 1, -1),
        ["negative-pages"] = TestData.Page(1, 25, -1, 5),
        ["zero-page-size"] = TestData.Page(1, 0, 1, 5),
        ["oversized-page"] = TestData.Page(1, 30, 1, 5),
        ["inconsistent-pages"] = TestData.Page(1, 25, 3, 10, TestData.Records(10)),
        ["short-page"] = TestData.Page(1, 25, 1, 10, TestData.Records(9)),
    };

    private static readonly Dictionary<string, InventoryPage> InvalidFirstPages =
    new()
    {
        ["page-size-changed"] = TestData.DatasetPage(60, 20, 2),
        ["total-records-changed"] = TestData.Page(2, 25, 3, 61, TestData.Records(25)),
        ["total-pages-changed"] = TestData.Page(2, 25, 4, 60, TestData.Records(25)),
    };

    /// <summary>
    /// Verifies that duplicate identical records across pages are discarded and counted in <see cref="RetrievedInventory.DuplicatesDiscarded"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncDiscardsIdenticalDuplicatesAndCountsThem()
    {
        var (r1, r2, r3) = (TestData.Raw(1), TestData.Raw(2), TestData.Raw(3));
        var client = new FakePageClient((page, _, _) => page == 1
            ? TestData.Page(1, 2, 2, 4, r1, r2)
            : TestData.Page(2, 2, 2, 4, r2, r3));

        var result = await Create(client, o => o.PageSize = 2).GetAllAsync(Ct.Token);

        Assert.Equal([r1, r2, r3], result.Records);
        Assert.Equal(1, result.DuplicatesDiscarded);
    }

    /// <summary>
    /// Verifies that an empty upstream dataset returns an empty record list after fetching the first page.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncEmptyDatasetIsValidAndEmpty()
    {
        var client = Dataset(0);

        var result = await Create(client).GetAllAsync(Ct.Token);

        Assert.Empty(result.Records);
        Assert.Single(client.Calls);
    }

    /// <summary>
    /// Verifies that conflicting records sharing the same identifier fail with <see cref="InventoryDataFailure.InvalidResponse"/> in strict mode.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncFailsWhenTheSameIdCarriesConflictingContent()
    {
        var client = new FakePageClient((page, _, _) => page == 1
            ? TestData.Page(1, 2, 2, 4, TestData.Raw(1), TestData.Raw(2))
            : TestData.Page(2, 2, 2, 4, TestData.Raw(2, price: 99m), TestData.Raw(3)));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => Create(client, o => o.PageSize = 2).GetAllAsync(Ct.Token));

        Assert.Equal(InventoryDataFailure.InvalidResponse, ex.Failure);
        Assert.Contains("conflicting records for id 2", ex.Message);
    }

    /// <summary>
    /// Verifies that all pages are fetched across full and partial final pages while preserving record and page ordering.
    /// </summary>
    /// <param name="total">The total number of records in the simulated dataset.</param>
    /// <param name="expectedPages">The expected number of pages required to retrieve all records.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData(57, 3)] // last page partial
    [InlineData(50, 2)] // last page exactly full
    [InlineData(26, 2)] // one record spills onto page 2
    public async Task GetAllAsyncFetchesEveryPageAndKeepsPageOrder(int total, int expectedPages)
    {
        var client = Dataset(total);

        var result = await Create(client).GetAllAsync(Ct.Token);

        Assert.Equal(total, result.Records.Count);
        Assert.Equal(Enumerable.Range(1, total).Select(i => (long?)i), result.Records.Select(r => r!.Id));
        Assert.Equal(Enumerable.Range(1, expectedPages), client.Calls.Select(c => c.Page).Order());
        Assert.All(client.Calls, c => Assert.Equal(25, c.PageSize));
    }

    /// <summary>
    /// Verifies that a pre-canceled <see cref="CancellationToken"/> aborts retrieval with <see cref="OperationCanceledException"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncHonoursCancellation()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create(Dataset(10)).GetAllAsync(cts.Token));
    }

    /// <summary>
    /// Verifies that null or ID-less records pass through without deduplication errors or duplicate counts.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncPassesThroughRecordsItCannotDeduplicate()
    {
        var noId = new RawInventoryRecord(null, "No id", "Cat", 1m, 1, TestData.T0);
        var client = new FakePageClient((_, _, _) => TestData.Page(1, 3, 1, 3, TestData.Raw(1), null, noId));

        var result = await Create(client, o => o.PageSize = 3).GetAllAsync(Ct.Token);

        Assert.Equal(3, result.Records.Count);
        Assert.Null(result.Records[1]);
        Assert.Equal(0, result.DuplicatesDiscarded);
    }

    /// <summary>
    /// Verifies that <see cref="InventoryDataException"/> errors thrown during subsequent page fetches propagate to the caller.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncPropagatesClientFailures()
    {
        var client = new FakePageClient((page, size, _) => page == 2
            ? throw new InventoryDataException(InventoryDataFailure.Unavailable, "boom")
            : TestData.DatasetPage(60, size, page));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => Create(client).GetAllAsync(Ct.Token));

        Assert.Equal(InventoryDataFailure.Unavailable, ex.Failure);
    }

    /// <summary>
    /// Verifies that page retrieval stops and fails when total pages exceed <see cref="InventoryApiOptions.MaxPages"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncRefusesToWalkMorePagesThanTheSafetyLimit()
    {
        var client = Dataset(250);

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => Create(client, o => o.MaxPages = 5).GetAllAsync(Ct.Token));

        Assert.Contains("safety limit of 5", ex.Message);
        Assert.Single(client.Calls);
    }

    /// <summary>
    /// Verifies that invalid or internally inconsistent first-page metadata fails with <see cref="InventoryDataFailure.InvalidResponse"/>.
    /// </summary>
    /// <param name="scenario">The name of the invalid first-page scenario under test.</param>
    /// <param name="expectedFragment">The expected substring in the resulting exception message.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("wrong-page", "requested page 1")]
    [InlineData("negative-records", "negative total")]
    [InlineData("negative-pages", "negative total")]
    [InlineData("zero-page-size", "page size 0")]
    [InlineData("oversized-page", "page size 30")]
    [InlineData("inconsistent-pages", "does not match")]
    public async Task GetAllAsyncRejectsAnInconsistentFirstPage(string scenario, string expectedFragment)
    {
        if (InconsistentFirstPages.TryGetValue(scenario, out var build))
        {
            var client = new FakePageClient((_, _, _) => build);

            var ex = await Assert.ThrowsAsync<InventoryDataException>(
                () => Create(client, o => o.MaxPageAttempts = 1).GetAllAsync(Ct.Token));

            Assert.Equal(InventoryDataFailure.InvalidResponse, ex.Failure);
            Assert.Contains(expectedFragment, ex.Message);
        }
    }

    /// <summary>
    /// Verifies that later pages whose pagination metadata contradicts the first page fail with <see cref="InventoryDataFailure.InvalidResponse"/>.
    /// </summary>
    /// <param name="scenario">The name of the contradicting page scenario under test.</param>
    /// <param name="expectedFragment">The expected substring in the resulting exception message.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("page-size-changed", "page size changed")]
    [InlineData("total-records-changed", "totals changed")]
    [InlineData("total-pages-changed", "totals changed")]
    public async Task GetAllAsyncRejectsPagesThatContradictTheFirstPage(string scenario, string expectedFragment)
    {
        if (InvalidFirstPages.TryGetValue(scenario, out var altered))
        {
            var client = new FakePageClient((page, _, _) => page == 2 ? altered : TestData.DatasetPage(60, 25, page));

            var ex = await Assert.ThrowsAsync<InventoryDataException>(
                () => Create(client, o => o.MaxPageAttempts = 1).GetAllAsync(Ct.Token));

            Assert.Equal(InventoryDataFailure.InvalidResponse, ex.Failure);
            Assert.Contains(expectedFragment, ex.Message);
        }
    }

    /// <summary>
    /// Verifies that concurrent page requests never exceed <see cref="InventoryApiOptions.MaxConcurrentRequests"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncRespectsTheConcurrencyLimit()
    {
        var client = new FakePageClient((page, size, _) => TestData.DatasetPage(200, size, page), TimeSpan.FromMilliseconds(15));

        await Create(client, o => o.MaxConcurrentRequests = 2).GetAllAsync(Ct.Token);

        Assert.Equal(8, client.Calls.Count);
        Assert.InRange(client.MaxInFlight, 1, 2);
    }

    /// <summary>
    /// Verifies that a short page is retried up to <see cref="InventoryApiOptions.MaxPageAttempts"/> and succeeds when a retry returns full content.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncRetriesAPageWhoseContentIsShortThenSucceeds()
    {
        int capturedAttempt = 0;
        var client = new FakePageClient((page, size, attempt) =>
        {
            capturedAttempt = attempt;
            var good = TestData.DatasetPage(60, size, page);
            return page == 2 && attempt == 1
                ? TestData.Page(2, good.PageSize, good.TotalPages, good.TotalRecords, [.. good.Records.Take(good.Records.Count - 1)])
                : good;
        });

        PagedInventoryRecordSource inventoryClient = Create(client);

        _ = await inventoryClient.GetAllAsync(Ct.Token);
        var result = await inventoryClient.GetAllAsync(Ct.Token);

        Assert.Equal(60, result.Records.Count);
        Assert.Equal(2, client.Calls.Count(c => c.Page == 1));
        Assert.Equal(2, capturedAttempt);

        client = new FakePageClient((page, size, _) =>
        {
            var good = TestData.DatasetPage(60, size, page);
            return page == 2
                ? TestData.Page(2, good.PageSize, good.TotalPages, good.TotalRecords, [.. good.Records.Take(1)])
                : good;
        });

        result = await Create(client).GetAllAsync(Ct.Token);

        Assert.Equal(36, result.Records.Count);
        Assert.Equal(1, client.Calls.Count(c => c.Page == 1));
    }

    /// <summary>
    /// Verifies that a single-page dataset returns all records with zero duplicates discarded.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncSinglePageReturnsEveryRecord()
    {
        var client = Dataset(10);

        var result = await Create(client).GetAllAsync(Ct.Token);

        Assert.Equal(10, result.Records.Count);
        Assert.Equal(0, result.DuplicatesDiscarded);
        Assert.Equal([(1, 25)], client.Calls);
    }

    /// <summary>
    /// Verifies that enabling <see cref="InventoryApiOptions.AllowLenientDuplicates"/> keeps the duplicate with the latest timestamp.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncWhenAllowLenientDuplicatesEnabledKeepsRecordWithLatestLastUpdated()
    {
        var t1 = new DateTimeOffset(2026, 10, 15, 10, 0, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero);

        var older = new RawInventoryRecord(1001, "Printer v1", "Electronics", 100m, 5, t1);
        var newer = new RawInventoryRecord(1001, "Printer v2", "Electronics", 120m, 8, t2);
        var tie = new RawInventoryRecord(1001, "Printer tie", "Electronics", 130m, 9, t2);

        var client = new FakePageClient((_, _, _) => TestData.Page(1, 20, 1, 3, older, newer, tie));

        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            ApiKey = "test-key",
            PageSize = 20,
            AllowLenientDuplicates = true,
        });

        var sut = new PagedInventoryRecordSource(client, options, NullLogger<PagedInventoryRecordSource>.Instance);
        var result = await sut.GetAllAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, result.DuplicatesDiscarded);
        var item = Assert.Single(result.Records);
        Assert.NotNull(item);
        Assert.Equal("Printer v2", item.Name);
    }

    /// <summary>
    /// Verifies that exceeding <see cref="InventoryApiOptions.OverallTimeout"/> throws an <see cref="InventoryDataException"/> with <see cref="InventoryDataFailure.Timeout"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncWhenOverallTimeoutExpiresThrowsTimeoutInventoryDataException()
    {
        var slowClient = new DelegateInventoryPageClient((_, _, ct) =>
        {
            var tcs = new TaskCompletionSource<InventoryPage>(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => tcs.TrySetCanceled(ct));
            return tcs.Task;
        });

        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            ApiKey = "test-key",
            PageSize = 20,
            OverallTimeout = TimeSpan.FromMilliseconds(30),
        });

        var sut = new PagedInventoryRecordSource(slowClient, options, NullLogger<PagedInventoryRecordSource>.Instance);

        var ex = await Assert.ThrowsAsync<InventoryDataException>(
            () => sut.GetAllAsync(TestContext.Current.CancellationToken));

        Assert.Equal(InventoryDataFailure.Timeout, ex.Failure);
    }

    /// <summary>
    /// Verifies that subsequent page requests use the server-clamped page size echoed by the first page.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncWhenServerClampsPageSizeUsesTheServersSizeForLaterPages()
    {
        var client = Dataset(45, pageSizeServerUses: 20);

        var result = await Create(client).GetAllAsync(Ct.Token);

        Assert.Equal(45, result.Records.Count);
        Assert.Equal(25, client.Calls.Single(c => c.Page == 1).PageSize);
        Assert.All(client.Calls.Where(c => c.Page > 1), c => Assert.Equal(20, c.PageSize));
    }

    private static PagedInventoryRecordSource Create(IInventoryPageClient client, Action<InventoryApiOptions>? configure = null)
    {
        var fakeCollector = FakeLogCollector.Create(new FakeLogCollectorOptions { FilteredLevels = new HashSet<LogLevel>([LogLevel.Information]) });
        var fakeLogger = new FakeLogger<PagedInventoryRecordSource>(fakeCollector);

        var options = new InventoryApiOptions
        {
            BaseUrl = "https://inventory.test/",
            ApiKey = "key",
            PageSize = 25,
            MaxConcurrentRequests = 4,
            MaxPages = 100,
            MaxPageAttempts = 3,
        };
        configure?.Invoke(options);
        return new PagedInventoryRecordSource(client, Options.Create(options), fakeLogger);
    }

    private static FakePageClient Dataset(int total, int pageSizeServerUses = 0) =>
        new((page, requested, _) => TestData.DatasetPage(total, pageSizeServerUses > 0 ? pageSizeServerUses : requested, page));

    private sealed class DelegateInventoryPageClient(
        Func<int, int, CancellationToken, Task<InventoryPage>> getPageAsync) : IInventoryPageClient
    {
        /// <summary>Retrieves one page of inventory records from the upstream API.</summary>
        /// <param name="page">The one-based page number to retrieve.</param>
        /// <param name="pageSize">The requested number of records per page.</param>
        /// <param name="cancellationToken">Cancels the HTTP request.</param>
        /// <returns>The page and its pagination metadata.</returns>
        /// <exception cref="InventoryDataException">The page could not be retrieved or its response could not be read.</exception>
        public Task<InventoryPage> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken) =>
            getPageAsync(page, pageSize, cancellationToken);
    }
}
