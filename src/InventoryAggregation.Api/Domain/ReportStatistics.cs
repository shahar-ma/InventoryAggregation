using InventoryAggregation.Api.Aggregation;

namespace InventoryAggregation.Api.Domain;

/// <summary>Data-quality counts and retrieval metadata for a generated inventory report.</summary>
/// <param name="RecordsRetrieved">Total raw records retrieved before deduplication.</param>
/// <param name="DuplicatesDiscarded">Number of duplicate records discarded.</param>
/// <param name="InvalidRecordsExcluded">Number of invalid records excluded during sanitization.</param>
/// <param name="ZeroQuantityRecordsExcluded">Number of valid zero-quantity records excluded from category totals.</param>
/// <param name="AvailableRecords">Total number of records included across all returned categories.</param>
/// <param name="Warnings">Capped validation warning messages.</param>
/// <param name="IsStale">Indicates whether the underlying dataset was served from an expired cache entry.</param>
/// <param name="DataFetchedAtUtc">UTC timestamp when the underlying dataset was fetched from the upstream API.</param>
/// <param name="Query">Query parameters used to generate the report.</param>
/// <param name="IsComplete">
/// <see langword="false"/> when the number of records received does not match the total the upstream reported, i.e. the
/// figures may be missing data. Always <see langword="true"/> when the upstream reported no total.
/// </param> 
public sealed record ReportStatistics(
    int RecordsRetrieved,
    int DuplicatesDiscarded,
    int InvalidRecordsExcluded,
    int ZeroQuantityRecordsExcluded,
    int AvailableRecords,
    IReadOnlyList<string> Warnings,
    bool IsStale = false,
    DateTimeOffset? DataFetchedAtUtc = null,
    ReportQuery? Query = null,
    bool IsComplete = true);