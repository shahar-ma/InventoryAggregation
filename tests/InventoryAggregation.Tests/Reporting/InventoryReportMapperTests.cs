namespace InventoryAggregation.Tests.Reporting;

using System.Text.Json;
using InventoryAggregation.Api.Contracts;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Tests.Support;

/// <summary>
/// Unit tests for <see cref="InventoryReportMapper"/> verifying timestamp UTC conversion and ISO-8601 <c>Z</c> JSON serialization.
/// </summary>
public class InventoryReportMapperTests
{
    /// <summary>
    /// Verifies that nullable <see cref="ReportStatistics.DataFetchedAtUtc"/> maps to UTC <see cref="DateTime"/> or <see langword="null"/>.
    /// </summary>
    /// <param name="hasFetchedTimestamp">Indicates whether a non-null fetch timestamp is supplied on the report statistics.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToResponseMapsNullableDataFetchedAtUtc(bool hasFetchedTimestamp)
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

    /// <summary>
    /// Verifies that <see cref="InventoryReportMapper.ToResponse"/> serializes <c>generatedAt</c> and <c>dataFetchedAt</c> as UTC with a <c>Z</c> suffix across time offsets.
    /// </summary>
    /// <param name="offsetHours">The source timezone offset in hours used to construct input timestamps.</param>
    [Theory]
    [InlineData(0)] // zero offset: the case that used to serialise as "+00:00"
    [InlineData(2)]
    [InlineData(-5)]
    public void ToResponseSerialisesGeneratedAtAndDataFetchedAtAsUtcWithAZSuffix(int offsetHours)
    {
        var offset = TimeSpan.FromHours(offsetHours);
        var generatedAt = new DateTimeOffset(2026, 10, 15, 16, 30, 0, TimeSpan.Zero).ToOffset(offset);
        var fetchedAt = new DateTimeOffset(2026, 10, 15, 12, 0, 0, TimeSpan.Zero).ToOffset(offset);
        var stats = new ReportStatistics(0, 0, 0, 0, 0, [], DataFetchedAtUtc: fetchedAt);

        var response = InventoryReportMapper.ToResponse(new InventoryReport(generatedAt, [], stats));

        Assert.Equal(DateTimeKind.Utc, response.Summary.GeneratedAt.Kind);
        Assert.Equal(new DateTime(2026, 10, 15, 16, 30, 0, DateTimeKind.Utc), response.Summary.GeneratedAt);

        var json = JsonSerializer.Serialize(response.Summary, TestData.JsonSerializerWebOptions);
        Assert.Contains("\"generatedAt\":\"2026-10-15T16:30:00Z\"", json);
        Assert.Contains("\"dataFetchedAt\":\"2026-10-15T12:00:00Z\"", json);
        Assert.DoesNotContain("+00:00", json);
    }
}