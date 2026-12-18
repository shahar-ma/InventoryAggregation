namespace InventoryAggregation.Api.Contracts;

using InventoryAggregation.Api.Domain;

/// <summary>Maps internal <see cref="InventoryReport"/> domain models to HTTP response contracts.</summary>
public static class InventoryReportMapper
{
    /// <summary>Converts an <see cref="InventoryReport"/> into an <see cref="InventoryReportResponse"/>.</summary>
    /// <param name="report">The domain inventory report to map.</param>
    /// <returns>The serialized HTTP response DTO.</returns>
    public static InventoryReportResponse ToResponse(InventoryReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var categories = report.Categories
            .Select(ToCategoryResponse)
            .ToList();

        var stats = report.Statistics;
        var summary = new InventorySummaryResponse(
            GeneratedAt: report.GeneratedAt.UtcDateTime,
            RecordsRetrieved: stats.RecordsRetrieved,
            DuplicatesDiscarded: stats.DuplicatesDiscarded,
            InvalidRecordsExcluded: stats.InvalidRecordsExcluded,
            ZeroQuantityRecordsExcluded: stats.ZeroQuantityRecordsExcluded,
            AvailableRecords: stats.AvailableRecords,
            Warnings: stats.Warnings,
            IsStale: stats.IsStale,
            DataFetchedAt: stats.DataFetchedAtUtc?.UtcDateTime,
            IsComplete: stats.IsComplete);

        return new InventoryReportResponse(categories, summary);
    }

    private static CategoryResponse ToCategoryResponse(CategoryAggregate category) =>
            new(
                Category: category.Category,
                TotalInventoryValue: category.TotalInventoryValue,
                AvailableRecordCount: category.AvailableRecordCount,
                MostRecentlyUpdated: new MostRecentlyUpdatedResponse(
                    Id: category.MostRecentlyUpdated.Id,
                    Name: category.MostRecentlyUpdated.Name,
                    LastUpdated: category.MostRecentlyUpdated.LastUpdatedUtc),
                Items: [
                    .. category.Items
                    .Select(static item => new ItemResponse(
                        Id: item.Id,
                        Name: item.Name,
                        Price: item.Price,
                        Quantity: item.Quantity,
                        LastUpdated: item.LastUpdatedUtc)),
                       ]);
}
