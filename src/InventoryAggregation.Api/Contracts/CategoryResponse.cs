namespace InventoryAggregation.Api.Contracts;

/// <summary>Available inventory aggregated for a single category.</summary>
/// <param name="Category">The normalized category display name.</param>
/// <param name="TotalInventoryValue">Sum of <c>price * quantity</c> across all included items in the category, rounded to two decimal places.</param>
/// <param name="AvailableRecordCount">Number of inventory records included in this category.</param>
/// <param name="MostRecentlyUpdated">The item in the category with the latest <c>lastUpdated</c> timestamp.</param>
/// <param name="Items">The individual inventory items contributing to this category, ordered by identifier.</param>
public sealed record CategoryResponse(
    string Category,
    decimal TotalInventoryValue,
    int AvailableRecordCount,
    MostRecentlyUpdatedResponse MostRecentlyUpdated,
    IReadOnlyList<ItemResponse> Items);
