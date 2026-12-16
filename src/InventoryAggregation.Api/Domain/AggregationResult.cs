namespace InventoryAggregation.Api.Domain;

/// <summary>
/// Represents the outcome of aggregating sanitized inventory records by category.
/// </summary>
/// <param name="Categories">The aggregated inventory totals, counts, and items grouped by category.</param>
/// <param name="ZeroQuantityExcluded">How many zero-quantity records were excluded from every figure.</param>
public sealed record AggregationResult(IReadOnlyList<CategoryAggregate> Categories, int ZeroQuantityExcluded);
