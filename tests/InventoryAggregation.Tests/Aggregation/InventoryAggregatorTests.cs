using InventoryAggregation.Api.Aggregation;
using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;

namespace InventoryAggregation.Tests.Aggregation;

public class InventoryAggregatorTests
{
    private readonly InventoryAggregator _sut = new();

    [Fact]
    public void Aggregate_ReproducesTheAssignmentExample()
    {
        var printer = TestData.Record(1001, "Electronics", 149.99m, 12) with { Name = "Thermal Receipt Printer" };

        var result = _sut.Aggregate([printer]);

        var category = Assert.Single(result.Categories);
        Assert.Equal("Electronics", category.Category);
        Assert.Equal(1799.88m, category.TotalInventoryValue);
        Assert.Equal(1, category.AvailableRecordCount);
        Assert.Equal(printer, category.MostRecentlyUpdated);
        Assert.Equal([printer], category.Items);
        Assert.Equal(0, result.ZeroQuantityExcluded);
    }

    [Fact]
    public void Aggregate_ExcludesZeroQuantityRecords_FromEveryFigure()
    {
        var kept = TestData.Record(1, "Electronics", 10m, 2, T(0));
        var zeroButNewer = TestData.Record(2, "Electronics", 1000m, 0, T(5));
        var onlyZero = TestData.Record(3, "Ghost", 5m, 0);

        var result = _sut.Aggregate([kept, zeroButNewer, onlyZero]);

        var category = Assert.Single(result.Categories);   // "Ghost" disappears entirely
        Assert.Equal(20m, category.TotalInventoryValue);
        Assert.Equal(1, category.AvailableRecordCount);
        Assert.Equal(kept, category.MostRecentlyUpdated);  // the newer zero-quantity record must not win
        Assert.Equal([kept], category.Items);
        Assert.Equal(2, result.ZeroQuantityExcluded);
    }

    [Fact]
    public void Aggregate_GroupsCategoriesCaseInsensitively_AndOrdersOutputDeterministically()
    {
        var furniture = TestData.Record(5, "Furniture", 100m, 1);
        var electronics = TestData.Record(2, "Electronics", 10m, 1);
        var electronicsLower = TestData.Record(3, "electronics", 20m, 1);

        var result = _sut.Aggregate([furniture, electronicsLower, electronics]);

        Assert.Equal(["Electronics", "Furniture"], result.Categories.Select(c => c.Category));
        var merged = result.Categories[0];
        Assert.Equal(2, merged.AvailableRecordCount);
        Assert.Equal(30m, merged.TotalInventoryValue);
        Assert.Equal([2L, 3L], merged.Items.Select(i => i.Id));  // items ordered by id
    }

    [Fact]
    public void Aggregate_PicksTheNewestRecord_AndBreaksTiesByLowestId()
    {
        var older = TestData.Record(1, "A", 1m, 1, T(0));
        var newestHighId = TestData.Record(9, "A", 1m, 1, T(2));
        var tieLowId = TestData.Record(4, "A", 1m, 1, T(2));

        var result = _sut.Aggregate([older, newestHighId, tieLowId]);

        Assert.Equal(4, Assert.Single(result.Categories).MostRecentlyUpdated.Id);
    }

    [Fact]
    public void Aggregate_SumsPriceTimesQuantity_AndRoundsHalfAwayFromZeroToCents()
    {
        var sum = _sut.Aggregate([TestData.Record(1, "A", 19.99m, 3), TestData.Record(2, "A", 5.50m, 2)]);
        var rounding = _sut.Aggregate([TestData.Record(3, "B", 1.005m, 1)]);

        Assert.Equal(70.97m, sum.Categories[0].TotalInventoryValue);
        Assert.Equal(1.01m, rounding.Categories[0].TotalInventoryValue);
    }

    [Fact]
    public void Aggregate_OfNothing_IsEmpty()
    {
        var result = _sut.Aggregate([]);

        Assert.Empty(result.Categories);
        Assert.Equal(0, result.ZeroQuantityExcluded);
    }

    [Fact]
    [ExcludeFromCodeCoverage]
    public void Aggregate_RejectsNullInput() =>
        Assert.Throws<ArgumentNullException>(() => _sut.Aggregate(null!));

    [Fact]
    public void Aggregate_WithCategoryFilter_ReturnsOnlyMatchingCategory()
    {
        var sut = new InventoryAggregator();
        var records = new[]
        {
            TestData.Record(1, "Electronics", price: 100m, quantity: 2, name: "Laptop"),
            TestData.Record(2, "Furniture", price: 250m, quantity: 1, name: "Desk"),
        };

        var query = new ReportQuery(Category: "electronics", MinValue: null, SortBy: QuerySortField.Category);
        var result = sut.Aggregate(records, query);

        var item = Assert.Single(result.Categories);
        Assert.NotNull(item);
        Assert.Equal("Electronics", item.Category);
        Assert.NotNull(query.Key);
        query = new ReportQuery(MinValue: 1000);
        Assert.NotNull(query.Key);
    }

    [Fact]
    public void Aggregate_WithMinValueFilter_ExcludesCategoriesBelowThreshold()
    {
        var sut = new InventoryAggregator();
        var records = new[]
        {
            TestData.Record(1, "Accessories", price: 10m, quantity: 5, name: "Cable"),   // 50
            TestData.Record(2, "Electronics", price: 500m, quantity: 2, name: "Laptop"), // 1000
        };

        var query = new ReportQuery(Category: null, MinValue: 500m, SortBy: QuerySortField.Category, IncludeZero: true);
        var result = sut.Aggregate(records, query);

        var item = Assert.Single(result.Categories);
        Assert.NotNull(item);
        Assert.Equal("Electronics", item.Category);
    }

    [Theory]
    [InlineData(QuerySortField.Value, new[] { "Electronics", "Furniture", "Books" })]
    [InlineData(QuerySortField.Count, new[] { "Books", "Electronics", "Furniture" })]
    [InlineData(QuerySortField.Updated, new[] { "Books", "Electronics", "Furniture" })]
    [InlineData(null, new[] { "Books", "Electronics", "Furniture" })]
    public void Aggregate_WithSortBy_OrdersCategoriesAccordingly(QuerySortField? sortBy, string[] expectedOrder)
    {
        var sut = new InventoryAggregator();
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

        var result = sut.Aggregate(records, new ReportQuery(Category: null, MinValue: null, SortBy: sortBy));

        Assert.Equal(expectedOrder, result.Categories.Select(c => c.Category).ToArray());
    }

    [Fact]
    public async Task GetAllAsync_WithLenientDuplicates_KeepsFirstRecordWhenDuplicateIsOlderOrEqual()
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
            AllowLenientDuplicates = true
        });

        var client = new FakePageClient((_, _, _) => new InventoryPage(
            Page: 1,
            PageSize: 10,
            TotalPages: 1,
            TotalRecords: 3,
            Records: [newer, olderConflict, tieConflict],
            NullLogger<PagedInventoryRecordSource>.Instance));

        var sut = new PagedInventoryRecordSource(client, options, NullLogger<PagedInventoryRecordSource>.Instance);

        var result = await sut.GetAllAsync(CancellationToken.None);

        var kept = Assert.Single(result.Records);
        Assert.Equal("Widget", kept!.Name);
        Assert.Equal(2, result.DuplicatesDiscarded);
    }

    [Fact]
    public async Task GetAllAsync_WithZeroOverallTimeout_DisablesDeadlineAndCompletes()
    {
        var record = new RawInventoryRecord(1, "Widget", "Tools", 10m, 5, DateTimeOffset.UtcNow);
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            PageSize = 10,
            MaxPages = 10,
            MaxPageAttempts = 1,
            MaxConcurrentRequests = 1,
            OverallTimeout = TimeSpan.Zero
        });

        var client = new FakePageClient((_, _, _) => new InventoryPage(
            Page: 1,
            PageSize: 10,
            TotalPages: 1,
            TotalRecords: 1,
            Records: [record], NullLogger<InventoryPage>.Instance));

        var sut = new PagedInventoryRecordSource(client, options, NullLogger<PagedInventoryRecordSource>.Instance);

        var result = await sut.GetAllAsync(CancellationToken.None);

        Assert.Single(result.Records);
    }

    [Fact]
    public async Task GetAllAsync_WhenClientThrowsOperationCanceledWithoutTokenCancellation_PropagatesOperationCanceledException()
    {
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://example.test",
            PageSize = 10,
            MaxPages = 10,
            MaxPageAttempts = 1,
            MaxConcurrentRequests = 1,
            OverallTimeout = TimeSpan.FromSeconds(30)
        });

        var client = new FakePageClient((_, _, _) => throw new OperationCanceledException("Upstream canceled"));
        var sut = new PagedInventoryRecordSource(client, options, NullLogger<PagedInventoryRecordSource>.Instance);

        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.GetAllAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetAllAsync_WithLenientDuplicates_HandlesNullAndOlderLastUpdated()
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
            AllowLenientDuplicates = true
        });

        var client = new FakePageClient((_, _, _) => new InventoryPage(
            Page: 1,
            PageSize: 10,
            TotalPages: 1,
            TotalRecords: 2,
            Records: [withTimestamp, withoutTimestamp],
            NullLogger<InventoryPage>.Instance));

        var sut = new PagedInventoryRecordSource(client, options, NullLogger<PagedInventoryRecordSource>.Instance);

        var result = await sut.GetAllAsync(CancellationToken.None);

        var kept = Assert.Single(result.Records);
        Assert.Equal("Widget", kept!.Name);
        Assert.Equal(1, result.DuplicatesDiscarded);
    }

    private static DateTime T(int hours) => TestData.T0.UtcDateTime.AddHours(hours);
}
