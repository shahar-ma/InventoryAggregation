namespace InventoryAggregation.Tests.Aggregation;

using System.Diagnostics.CodeAnalysis;
using InventoryAggregation.Api.Aggregation;
using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// Unit and integration tests for <see cref="InventoryAggregator"/> and <see cref="PagedInventoryRecordSource"/>
/// aggregation, filtering, sorting, duplicate handling, and cancellation behavior.
/// </summary>
public class InventoryAggregatorTests
{
    private readonly InventoryAggregator sut = new();

    /// <summary>
    /// Verifies that records with zero quantity are excluded from category totals, counts, and recency selection.
    /// </summary>
    [Fact]
    public void AggregateExcludesZeroQuantityRecordsFromEveryFigure()
    {
        var kept = TestData.Record(1, "Electronics", 10m, 2, T(0));
        var zeroButNewer = TestData.Record(2, "Electronics", 1000m, 0, T(5));
        var onlyZero = TestData.Record(3, "Ghost", 5m, 0);

        var result = sut.Aggregate([kept, zeroButNewer, onlyZero]);

        var category = Assert.Single(result.Categories);   // "Ghost" disappears entirely
        Assert.Equal(20m, category.TotalInventoryValue);
        Assert.Equal(1, category.AvailableRecordCount);
        Assert.Equal(kept, category.MostRecentlyUpdated);  // the newer zero-quantity record must not win
        Assert.Equal([kept], category.Items);
        Assert.Equal(2, result.ZeroQuantityExcluded);
    }

    /// <summary>
    /// Verifies that category names are grouped case-insensitively and results are deterministically ordered.
    /// </summary>
    [Fact]
    public void AggregateGroupsCategoriesCaseInsensitivelyAndOrdersOutputDeterministically()
    {
        var furniture = TestData.Record(5, "Furniture", 100m, 1);
        var electronics = TestData.Record(2, "Electronics", 10m, 1);
        var electronicsLower = TestData.Record(3, "electronics", 20m, 1);

        var result = sut.Aggregate([furniture, electronicsLower, electronics]);

        Assert.Equal(["Electronics", "Furniture"], result.Categories.Select(c => c.Category));
        var merged = result.Categories[0];
        Assert.Equal(2, merged.AvailableRecordCount);
        Assert.Equal(30m, merged.TotalInventoryValue);
        Assert.Equal([2L, 3L], merged.Items.Select(i => i.Id));  // items ordered by id
    }

    /// <summary>
    /// Verifies that aggregating an empty sequence returns no categories and zero excluded records.
    /// </summary>
    [Fact]
    public void AggregateOfNothingIsEmpty()
    {
        var result = sut.Aggregate([]);

        Assert.Empty(result.Categories);
        Assert.Equal(0, result.ZeroQuantityExcluded);
    }

    /// <summary>
    /// Verifies that the newest record is chosen per category and timestamp ties are broken by lowest identifier.
    /// </summary>
    [Fact]
    public void AggregatePicksTheNewestRecordAndBreaksTiesByLowestId()
    {
        var older = TestData.Record(1, "A", 1m, 1, T(0));
        var newestHighId = TestData.Record(9, "A", 1m, 1, T(2));
        var tieLowId = TestData.Record(4, "A", 1m, 1, T(2));

        var result = sut.Aggregate([older, newestHighId, tieLowId]);

        Assert.Equal(4, Assert.Single(result.Categories).MostRecentlyUpdated.Id);
    }

    /// <summary>
    /// Verifies that passing a <see langword="null"/> record sequence throws <see cref="ArgumentNullException"/>.
    /// </summary>
    [Fact]
    [ExcludeFromCodeCoverage]
    public void AggregateRejectsNullInput() =>
        Assert.Throws<ArgumentNullException>(() => sut.Aggregate(null!));

    /// <summary>
    /// Verifies that aggregating the sample record reproduces the expected category totals, counts, and metadata.
    /// </summary>
    [Fact]
    public void AggregateReproducesTheAssignmentExample()
    {
        var printer = TestData.Record(1001, "Electronics", 149.99m, 12) with { Name = "Thermal Receipt Printer" };

        var result = sut.Aggregate([printer]);

        var category = Assert.Single(result.Categories);
        Assert.Equal("Electronics", category.Category);
        Assert.Equal(1799.88m, category.TotalInventoryValue);
        Assert.Equal(1, category.AvailableRecordCount);
        Assert.Equal(printer, category.MostRecentlyUpdated);
        Assert.Equal([printer], category.Items);
        Assert.Equal(0, result.ZeroQuantityExcluded);
    }

    /// <summary>
    /// Verifies that category totals sum price times quantity and round half away from zero to two decimal places.
    /// </summary>
    [Fact]
    public void AggregateSumsPriceTimesQuantityAndRoundsHalfAwayFromZeroToCents()
    {
        var sum = sut.Aggregate([TestData.Record(1, "A", 19.99m, 3), TestData.Record(2, "A", 5.50m, 2)]);
        var rounding = sut.Aggregate([TestData.Record(3, "B", 1.005m, 1)]);

        Assert.Equal(70.97m, sum.Categories[0].TotalInventoryValue);
        Assert.Equal(1.01m, rounding.Categories[0].TotalInventoryValue);
    }

    /// <summary>
    /// Verifies that filtering by category returns only the matching category.
    /// </summary>
    [Fact]
    public void AggregateWithCategoryFilterReturnsOnlyMatchingCategory()
    {
        var aggregator = new InventoryAggregator();
        var records = new[]
        {
            TestData.Record(1, "Electronics", price: 100m, quantity: 2, name: "Laptop"),
            TestData.Record(2, "Furniture", price: 250m, quantity: 1, name: "Desk"),
        };

        var query = new ReportQuery(Category: "electronics", MinValue: null, SortBy: QuerySortField.Category);
        var result = aggregator.Aggregate(records, query);

        var item = Assert.Single(result.Categories);
        Assert.NotNull(item);
        Assert.Equal("Electronics", item.Category);
        Assert.NotNull(query.Key);
        query = new ReportQuery(MinValue: 1000);
        Assert.NotNull(query.Key);
    }

    /// <summary>
    /// Verifies that filtering by minimum value excludes categories whose total value falls below the threshold.
    /// </summary>
    [Fact]
    public void AggregateWithMinValueFilterExcludesCategoriesBelowThreshold()
    {
        var aggregator = new InventoryAggregator();
        var records = new[]
        {
            TestData.Record(1, "Accessories", price: 10m, quantity: 5, name: "Cable"),   // 50
            TestData.Record(2, "Electronics", price: 500m, quantity: 2, name: "Laptop"), // 1000
        };

        var query = new ReportQuery(Category: null, MinValue: 500m, SortBy: QuerySortField.Category, IncludeZero: true);
        var result = aggregator.Aggregate(records, query);

        var item = Assert.Single(result.Categories);
        Assert.NotNull(item);
        Assert.Equal("Electronics", item.Category);
    }

    /// <summary>
    /// Verifies that categories are ordered according to the requested <see cref="QuerySortField"/>.
    /// </summary>
    /// <param name="sortBy">The sort field specified in the query, or <see langword="null"/> for default ordering.</param>
    /// <param name="expectedOrder">The expected category order returned by aggregation.</param>
    [Theory]
    [InlineData(QuerySortField.Value, new[] { "Electronics", "Furniture", "Books" })]
    [InlineData(QuerySortField.Count, new[] { "Books", "Electronics", "Furniture" })]
    [InlineData(QuerySortField.Updated, new[] { "Books", "Electronics", "Furniture" })]
    [InlineData(null, new[] { "Books", "Electronics", "Furniture" })]
    public void AggregateWithSortByOrdersCategoriesAccordingly(QuerySortField? sortBy, string[] expectedOrder)
    {
        var aggregator = new InventoryAggregator();
        var records = new[]
        {
            // Books: 3 items, total 30
            TestData.Record(1, "Books", 10m, 1, name: "B1"),
            TestData.Record(2, "Books", 10m, 1, name: "B2"),
            TestData.Record(3, "Books", 10m, 1, name: "B3"),

            // Electronics: 2 items, total 1000
            TestData.Record(4, "Electronics", 500m, 1, name: "E1"),
            TestData.Record(5, "Electronics", 500m, 1, name: "E2"),

            // Furniture: 1 item, total 500
            TestData.Record(6, "Furniture", 500m, 1, name: "F1"),
        };

        var result = aggregator.Aggregate(records, new ReportQuery(Category: null, MinValue: null, SortBy: sortBy));

        Assert.Equal(expectedOrder, result.Categories.Select(c => c.Category).ToArray());
    }

    /// <summary>
    /// Verifies that <see cref="OperationCanceledException"/> thrown by the page client propagates when the caller token is not canceled.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncWhenClientThrowsOperationCanceledWithoutTokenCancellationPropagatesOperationCanceledException()
    {
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            PageSize = 10,
            MaxPages = 10,
            MaxPageAttempts = 1,
            MaxConcurrentRequests = 1,
            OverallTimeout = TimeSpan.FromSeconds(30),
        });

        var client = new FakePageClient((_, _, _) => throw new OperationCanceledException("Upstream canceled"));
        var source = new PagedInventoryRecordSource(client, options, NullLogger<PagedInventoryRecordSource>.Instance);

        await Assert.ThrowsAsync<OperationCanceledException>(() => source.GetAllAsync(CancellationToken.None));
    }

    /// <summary>
    /// Verifies that lenient duplicate handling discards duplicate records with missing or older timestamps.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncWithLenientDuplicatesHandlesNullAndOlderLastUpdated()
    {
        var t0 = DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var withTimestamp = new RawInventoryRecord(1, "Widget", "Tools", 10m, 5, t0);
        var withoutTimestamp = new RawInventoryRecord(1, "Widget No Timestamp", "Tools", 12m, 5, null);

        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            PageSize = 10,
            MaxPages = 10,
            MaxPageAttempts = 1,
            MaxConcurrentRequests = 1,
            OverallTimeout = TimeSpan.FromSeconds(10),
            AllowLenientDuplicates = true,
        });

        var client = new FakePageClient((_, _, _) => new InventoryPage(
            Page: 1,
            PageSize: 10,
            TotalPages: 1,
            TotalRecords: 2,
            Records: [withTimestamp, withoutTimestamp],
            NullLogger<InventoryPage>.Instance));

        var source = new PagedInventoryRecordSource(client, options, NullLogger<PagedInventoryRecordSource>.Instance);

        var result = await source.GetAllAsync(CancellationToken.None);

        var kept = Assert.Single(result.Records);
        Assert.Equal("Widget", kept!.Name);
        Assert.Equal(1, result.DuplicatesDiscarded);
    }

    /// <summary>
    /// Verifies that lenient duplicate handling retains the first record when a duplicate is older or has the same timestamp.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncWithLenientDuplicatesKeepsFirstRecordWhenDuplicateIsOlderOrEqual()
    {
        var t0 = DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var newer = new RawInventoryRecord(1, "Widget", "Tools", 10m, 5, t0.AddHours(2));
        var olderConflict = new RawInventoryRecord(1, "Widget Old", "Tools", 12m, 5, t0.AddHours(1));
        var tieConflict = new RawInventoryRecord(1, "Widget Tie", "Tools", 15m, 5, t0.AddHours(2));

        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            PageSize = 10,
            MaxPages = 10,
            MaxPageAttempts = 1,
            MaxConcurrentRequests = 1,
            OverallTimeout = TimeSpan.FromSeconds(10),
            AllowLenientDuplicates = true,
        });

        var client = new FakePageClient((_, _, _) => new InventoryPage(
            Page: 1,
            PageSize: 10,
            TotalPages: 1,
            TotalRecords: 3,
            Records: [newer, olderConflict, tieConflict],
            NullLogger<PagedInventoryRecordSource>.Instance));

        var source = new PagedInventoryRecordSource(client, options, NullLogger<PagedInventoryRecordSource>.Instance);

        var result = await source.GetAllAsync(CancellationToken.None);

        var kept = Assert.Single(result.Records);
        Assert.Equal("Widget", kept!.Name);
        Assert.Equal(2, result.DuplicatesDiscarded);
    }

    /// <summary>
    /// Verifies that setting <see cref="InventoryApiOptions.OverallTimeout"/> to <see cref="TimeSpan.Zero"/> disables the deadline and completes.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetAllAsyncWithZeroOverallTimeoutDisablesDeadlineAndCompletes()
    {
        var record = new RawInventoryRecord(1, "Widget", "Tools", 10m, 5, DateTimeOffset.UtcNow);
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            PageSize = 10,
            MaxPages = 10,
            MaxPageAttempts = 1,
            MaxConcurrentRequests = 1,
            OverallTimeout = TimeSpan.Zero,
        });

        var client = new FakePageClient((_, _, _) => new InventoryPage(
            Page: 1,
            PageSize: 10,
            TotalPages: 1,
            TotalRecords: 1,
            Records: [record],
            NullLogger<InventoryPage>.Instance));

        var source = new PagedInventoryRecordSource(client, options, NullLogger<PagedInventoryRecordSource>.Instance);

        var result = await source.GetAllAsync(CancellationToken.None);

        Assert.Single(result.Records);
    }

    private static DateTime T(int hours) => TestData.T0.UtcDateTime.AddHours(hours);
}
