namespace InventoryAggregation.Tests.Reporting;

using InventoryAggregation.Api.Aggregation;
using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Api.Reporting;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

/// <summary>An incomplete dataset must be visible to the caller: a flag plus a warning, not only a log line.</summary>
public class InventoryReportServiceCompletenessTests
{
    /// <summary>
    /// Verifies that an incompleteness warning is placed ahead of capped validation warnings in the generated report.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetReportAsyncKeepsTheIncompleteWarningAheadOfTheCappedValidationWarnings()
    {
        var invalid = Enumerable.Range(1, 80).Select(i => (RawInventoryRecord?)TestData.Raw(i, price: -1m)).ToList();
        var (service, cache) = Create(new RetrievedInventory(invalid, 0, ReportedTotalRecords: 100));
        using var cacheLifetime = cache;

        var report = await service.GetReportAsync(null, Ct.Token);

        Assert.False(report.Statistics.IsComplete);
        Assert.Equal(51, report.Statistics.Warnings.Count);   // 1 incompleteness notice + 50 capped validation warnings
        Assert.StartsWith("Incomplete dataset", report.Statistics.Warnings[0]);
        Assert.Equal(80, report.Statistics.InvalidRecordsExcluded);
    }

    /// <summary>
    /// Verifies that when fewer records arrive than reported, the report is marked incomplete and includes a warning while still aggregating received data.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetReportAsyncWhenFewerRecordsArrivedThanReportedFlagsTheReportAndWarns()
    {
        var (service, cache) = Create(TwoValidRecords(reportedTotal: 5));
        using var cacheLifetime = cache;

        var report = await service.GetReportAsync(null, Ct.Token);

        Assert.False(report.Statistics.IsComplete);
        var warning = Assert.Single(report.Statistics.Warnings);
        Assert.StartsWith("Incomplete dataset", warning);
        Assert.Contains("reported 5 records but 2 were received", warning);
        Assert.Equal(2, report.Categories.Count);   // the report is still built from what arrived
    }

    /// <summary>
    /// Verifies that reports are marked complete with no warnings when received counts match or no total was reported.
    /// </summary>
    /// <param name="reportedTotal">The total record count reported by the upstream source, or <see langword="null"/>.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData(2)] // totals agree
    [InlineData(null)] // upstream reported no total: nothing to compare
    public async Task GetReportAsyncWhenTheCountsAgreeIsCompleteWithNoWarning(int? reportedTotal)
    {
        var (service, cache) = Create(TwoValidRecords(reportedTotal));
        using var cacheLifetime = cache;

        var report = await service.GetReportAsync(null, Ct.Token);

        Assert.True(report.Statistics.IsComplete);
        Assert.Empty(report.Statistics.Warnings);
    }

    private static (InventoryReportService Service, ReportCache Cache) Create(RetrievedInventory retrieved)
    {
        var clock = new FakeTimeProvider(TestData.T0);
        var cache = new ReportCache(
            Options.Create(new InventoryApiOptions { CacheDuration = TimeSpan.FromMinutes(5) }),
            clock,
            NullLogger<ReportCache>.Instance);
        return (new InventoryReportService(new FixedSource(retrieved), new InventoryAggregator(), cache, clock), cache);
    }

    private static RetrievedInventory TwoValidRecords(int? reportedTotal) =>
        new([TestData.Raw(1, "Electronics", 10m, 2), TestData.Raw(2, "Furniture", 100m, 1)], 0, reportedTotal);

    private sealed class FixedSource(RetrievedInventory result) : IInventoryRecordSource
    {
        /// <summary>Retrieves and de-duplicates the complete upstream dataset.</summary>
        /// <param name="cancellationToken">Cancels retrieval of the dataset.</param>
        /// <returns>The retrieved raw records, the number of identical duplicates discarded, and the total the upstream reported.</returns>
        /// <exception cref="InventoryDataException">The upstream data could not be read or is structurally inconsistent.</exception>
        public Task<RetrievedInventory> GetAllAsync(CancellationToken cancellationToken) => Task.FromResult(result);
    }
}
