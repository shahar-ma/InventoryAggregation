namespace InventoryAggregation.Api.Contracts;

/// <summary>
/// Public response shape. Matches the shape suggested in the assignment, plus a <c>summary</c> block that makes data-quality
/// decisions (exclusions, discarded duplicates) visible to the caller instead of silent.
/// </summary>
/// <summary>Aggregated inventory categories and report-wide data-quality statistics.</summary>
/// <param name="Categories">Category summaries containing totals and available items.</param>
/// <param name="Summary">Report generation time and counts of retrieved, excluded, and available records.</param>
public sealed record InventoryReportResponse(IReadOnlyList<CategoryResponse> Categories, InventorySummaryResponse Summary);
