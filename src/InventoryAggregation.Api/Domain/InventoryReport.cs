namespace InventoryAggregation.Api.Domain;

/// <summary>
/// Represents an aggregated inventory report grouped by category along with dataset processing statistics.
/// </summary>
/// <param name="GeneratedAt">The UTC timestamp when the report was generated.</param>
/// <param name="Categories">The aggregated inventory results grouped by category, ordered alphabetically by category name.</param>
/// <param name="Statistics">Summary metrics and warnings describing record retrieval, deduplication, and validation exclusions.</param>
/// <param name="IsStale">
/// <see langword="true"/> when the dataset is older than its freshness window because refreshing it failed and the last
/// good copy is being served instead.
/// </param>
public sealed record InventoryReport(
    DateTimeOffset GeneratedAt,
    IReadOnlyList<CategoryAggregate> Categories,
    ReportStatistics Statistics,
    bool IsStale = false);
