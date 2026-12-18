namespace InventoryAggregation.Api.Reporting;

using InventoryAggregation.Api.Domain;

/// <summary>Represents the validated and deduplicated upstream dataset stored in <see cref="ReportCache"/>.</summary>
/// <param name="Records">Validated inventory records ready for per-request filtering and aggregation.</param>
/// <param name="RecordsRetrieved">Total raw records retrieved before deduplication.</param>
/// <param name="DuplicatesDiscarded">Number of duplicate records discarded.</param>
/// <param name="InvalidRecordsExcluded">Number of invalid records excluded during sanitization.</param>
/// <param name="Warnings">Capped validation warning messages, preceded by an incompleteness warning when the dataset is incomplete.</param>
/// <param name="FetchedAtUtc">UTC timestamp when the dataset was retrieved from the upstream API.</param>
/// <param name="IsComplete"><see langword="false"/> when fewer or more records arrived than the upstream reported, so figures may be missing data.</param>
public sealed record SanitizedInventoryBatch(
    IReadOnlyList<InventoryRecord> Records,
    int RecordsRetrieved,
    int DuplicatesDiscarded,
    int InvalidRecordsExcluded,
    IReadOnlyList<string> Warnings,
    DateTimeOffset FetchedAtUtc,
    bool IsComplete = true);
