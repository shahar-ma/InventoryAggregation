using InventoryAggregation.Api.Aggregation;
using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Api.Reporting;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace InventoryAggregation.Tests.Reporting;

/// <summary>An incomplete dataset must be visible to the caller: a flag plus a warning, not only a log line.</summary>
public class InventoryReportServiceCompletenessTests
{
    private sealed class FixedSource(RetrievedInventory result) : IInventoryRecordSource
    {
        public Task<RetrievedInventory> GetAllAsync(CancellationToken cancellationToken) => Task.FromResult(result);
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

    [Fact]
    public async Task GetReportAsync_WhenFewerRecordsArrivedThanReported_FlagsTheReportAndWarns()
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

    [Theory]
    [InlineData(2)]      // totals agree
    [InlineData(null)]   // upstream reported no total: nothing to compare
    public async Task GetReportAsync_WhenTheCountsAgree_IsCompleteWithNoWarning(int? reportedTotal)
    {
        var (service, cache) = Create(TwoValidRecords(reportedTotal));
        using var cacheLifetime = cache;

        var report = await service.GetReportAsync(null, Ct.Token);

        Assert.True(report.Statistics.IsComplete);
        Assert.Empty(report.Statistics.Warnings);
    }

    [Fact]
    public async Task GetReportAsync_KeepsTheIncompleteWarningAheadOfTheCappedValidationWarnings()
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
}
