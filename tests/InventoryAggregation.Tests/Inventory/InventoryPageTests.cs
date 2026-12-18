namespace InventoryAggregation.Tests.Inventory;

using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

/// <summary>A record count that differs from the page's position is accepted, but must be visible: logged as a warning.</summary>
public class InventoryPageTests
{
    private const int PageSize = 25;
    private const int TotalRecords = 60;   // 3 pages: 25, 25, 10

    /// <summary>
    /// Verifies that a page containing more records than expected for its position is accepted and logs a warning.
    /// </summary>
    [Fact]
    public void IsValidAnOversizedPageIsAcceptedTooAndLoggedAsAWarning()
    {
        var logger = new FakeLogger();

        var valid = PageHolding(logger, page: 3, count: 25).IsValid(3, out _);

        Assert.True(valid);
        var entry = Assert.Single(logger.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("Page 3: expected 10 records but received 25", entry.Message);
    }

    /// <summary>
    /// Verifies that pages matching their expected record count validate cleanly without logging warnings.
    /// </summary>
    /// <param name="page">The one-based page number being validated.</param>
    /// <param name="count">The number of records present on the page.</param>
    [Theory]
    [InlineData(1, 25)] // full page
    [InlineData(2, 25)] // full page
    [InlineData(3, 10)] // last page is partial by design
    public void IsValidAPageWithTheExpectedCountLogsNothing(int page, int count)
    {
        var logger = new FakeLogger();

        var valid = PageHolding(logger, page, count).IsValid(page, out _);

        Assert.True(valid);
        Assert.Empty(logger.Collector.GetSnapshot());
    }

    /// <summary>
    /// Verifies that a non-final page with fewer records than expected is accepted and logs warning event <c>1010</c>.
    /// </summary>
    [Fact]
    public void IsValidAShortPageIsAcceptedButLoggedAsAWarning()
    {
        var logger = new FakeLogger();

        var valid = PageHolding(logger, page: 2, count: 1).IsValid(2, out var message);

        Assert.True(valid);
        Assert.Null(message);
        var entry = Assert.Single(logger.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(1010, entry.Id.Id);
        Assert.Contains("Page 2: expected 25 records but received 1", entry.Message);
    }

    private static InventoryPage PageHolding(FakeLogger logger, int page, int count) =>
        new(page, PageSize, 3, TotalRecords, TestData.Records(count), logger);
}
