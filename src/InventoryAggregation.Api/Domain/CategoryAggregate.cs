namespace InventoryAggregation.Api.Domain;

/// <summary>
/// Represents the aggregated inventory summary and constituent items for a single product category.
/// </summary>
/// <param name="Category">The normalized category name.</param>
/// <param name="TotalInventoryValue">The sum of <see cref="InventoryRecord.Price"/> multiplied by <see cref="InventoryRecord.Quantity"/> across all available records in the category.</param>
/// <param name="AvailableRecordCount">The number of available (non-zero quantity) records belonging to the category.</param>
/// <param name="MostRecentlyUpdated">The record in the category with the latest <see cref="InventoryRecord.LastUpdatedUtc"/> timestamp.</param>
/// <param name="Items">The available inventory records from which the category totals were computed.</param>
public sealed record CategoryAggregate(
    string Category,
    decimal TotalInventoryValue,
    int AvailableRecordCount,
    InventoryRecord MostRecentlyUpdated,
    IReadOnlyList<InventoryRecord> Items);