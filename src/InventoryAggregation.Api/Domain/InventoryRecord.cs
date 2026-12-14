namespace InventoryAggregation.Api.Domain;

/// <summary>
/// A validated record. <see cref="LastUpdatedUtc"/> always has <see cref="DateTimeKind.Utc"/>.
/// </summary>
/// <param name="Id">The unique numeric identifier of the inventory item.</param>
/// <param name="Name">The trimmed display name of the inventory item.</param>
/// <param name="Category">The normalized category name to which the item belongs.</param>
/// <param name="Price">The unit price of the item (guaranteed non-negative).</param>
/// <param name="Quantity">The available stock quantity of the item (guaranteed non-negative).</param>
/// <param name="LastUpdatedUtc">The UTC timestamp indicating when the record was last modified.</param>
public sealed record InventoryRecord(
    long Id,
    string Name,
    string Category,
    decimal Price,
    int Quantity,
    DateTime LastUpdatedUtc);
