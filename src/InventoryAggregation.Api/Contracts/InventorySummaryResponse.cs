namespace InventoryAggregation.Api.Contracts;

/// <summary>Summary statistics and data-quality counters for the inventory report.</summary>
/// <param name="GeneratedAt">UTC timestamp when this report response was generated.</param>
/// <param name="RecordsRetrieved">Total raw records returned across all upstream pages before deduplication or validation.</param>
/// <param name="DuplicatesDiscarded">Number of duplicate records discarded during retrieval.</param>
/// <param name="InvalidRecordsExcluded">Number of malformed or invalid records excluded during sanitization.</param>
/// <param name="ZeroQuantityRecordsExcluded">Number of valid records with zero quantity excluded from category totals.</param>
/// <param name="AvailableRecords">Total number of records included across all returned categories.</param>
/// <param name="Warnings">Capped list of validation warnings describing excluded invalid records.</param>
/// <param name="IsStale">Indicates whether the underlying dataset was served from an expired cache entry due to an upstream failure.</param>
/// <param name="DataFetchedAt">UTC timestamp when the underlying inventory dataset was originally fetched from the upstream API.</param>
public sealed record InventorySummaryResponse(
    DateTimeOffset GeneratedAt,
    int RecordsRetrieved,
    int DuplicatesDiscarded,
    int InvalidRecordsExcluded,
    int ZeroQuantityRecordsExcluded,
    int AvailableRecords,
    IReadOnlyList<string> Warnings,
    bool IsStale = false,
    DateTime? DataFetchedAt = null);