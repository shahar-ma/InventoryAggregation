using InventoryAggregation.Api.Contracts;
using InventoryAggregation.Api.Domain;

namespace InventoryAggregation.Tests.Reporting;

public class InventoryReportMapperTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToResponse_MapsNullableDataFetchedAtUtc(bool hasFetchedTimestamp)
    {
        DateTimeOffset? fetchedAt = hasFetchedTimestamp
            ? new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero)
            : null;

        var stats = new ReportStatistics(
            RecordsRetrieved: 10,
            DuplicatesDiscarded: 0,
            InvalidRecordsExcluded: 0,
            ZeroQuantityRecordsExcluded: 0,
            AvailableRecords: 10,
            Warnings: [],
            IsStale: false,
            DataFetchedAtUtc: fetchedAt,
            Query: null);

        var report = new InventoryReport(DateTimeOffset.UtcNow, [], stats);
        var response = InventoryReportMapper.ToResponse(report);

        Assert.Equal(fetchedAt?.UtcDateTime, response.Summary.DataFetchedAt);
    }
}