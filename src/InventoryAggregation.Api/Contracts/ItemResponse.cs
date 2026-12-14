namespace InventoryAggregation.Api.Contracts;

/// <summary>An available inventory record contributing to a category total.</summary>
/// <param name="Id">The upstream record ID.</param>
/// <param name="Name">The record name.</param>
/// <param name="Price">The unit price.</param>
/// <param name="Quantity">The available quantity, always greater than zero.</param>
/// <param name="LastUpdated">The last-updated timestamp in UTC.</param>
public sealed record ItemResponse(
    long Id,
    string Name,
    decimal Price,
    int Quantity,
    DateTime LastUpdated);
