namespace InventoryAggregation.Api.Domain;

/// <summary>
/// A record exactly as the upstream sent it. Every field is nullable so that a missing field is detected and reported
/// by <see cref="Aggregation.RecordSanitizer"/> instead of silently becoming a default value.
/// </summary>
/// <param name="Id">The raw item identifier from the upstream payload.</param>
/// <param name="Name">The raw item name from the upstream payload.</param>
/// <param name="Category">The raw category name from the upstream payload.</param>
/// <param name="Price">The raw unit price from the upstream payload.</param>
/// <param name="Quantity">The raw stock quantity from the upstream payload.</param>
/// <param name="LastUpdated">The raw last-modified timestamp (including offset) from the upstream payload.</param>
public sealed record RawInventoryRecord(
    long? Id,
    string? Name,
    string? Category,
    decimal? Price,
    int? Quantity,
    DateTimeOffset? LastUpdated);