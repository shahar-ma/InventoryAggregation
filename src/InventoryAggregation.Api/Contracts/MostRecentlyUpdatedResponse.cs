namespace InventoryAggregation.Api.Contracts;

/// <summary>Identifies the most recently updated inventory item within a category.</summary>
/// <param name="Id">Unique identifier of the inventory record.</param>
/// <param name="Name">Product or item name.</param>
/// <param name="LastUpdated">UTC timestamp when the record was last updated.</param>
public sealed record MostRecentlyUpdatedResponse(
    long Id,
    string Name,
    DateTime LastUpdated);