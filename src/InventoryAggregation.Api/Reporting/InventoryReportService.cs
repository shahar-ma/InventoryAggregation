using InventoryAggregation.Api.Aggregation;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Api.Inventory;

namespace InventoryAggregation.Api.Reporting;

/// <summary>
/// Orchestrates retrieve -> sanitize -> aggregate and assembles the statistics. Scoped, so each report build resolves
/// a fresh typed HTTP client from the factory; only the finished report is kept (in the singleton <see cref="ReportCache"/>).
/// </summary>
/// <param name="source">The record source responsible for fetching and deduplicating the complete upstream dataset.</param>
/// <param name="aggregator">The aggregator that filters, groups, and sorts sanitized inventory records by category.</param>
/// <param name="cache">The singleton cache storing the most recently sanitized dataset batch.</param>
/// <param name="clock">The time provider used to stamp dataset fetch and report generation times.</param> 
public sealed class InventoryReportService(
    IInventoryRecordSource source,
    IInventoryAggregator aggregator,
    ReportCache cache,
    TimeProvider clock) : IInventoryReportService
{
    private const int MaxWarnings = 50;

    /// <summary>Gets an aggregated inventory report using the cached sanitized dataset and optional query filters.</summary>
    /// <param name="query">Optional filtering and sorting criteria.</param>
    /// <param name="cancellationToken">Cancels dataset retrieval or report construction.</param>
    /// <returns>The aggregated inventory report.</returns>
    public async Task<InventoryReport> GetReportAsync(ReportQuery? query = null, CancellationToken cancellationToken = default)
    {
        var lookup = await cache.GetOrCreateAsync(FetchAndSanitizeAsync, cancellationToken);
        var batch = lookup.Batch;
        var aggregation = aggregator.Aggregate(batch.Records, query);

        var statistics = new ReportStatistics(
            RecordsRetrieved: batch.RecordsRetrieved,
            DuplicatesDiscarded: batch.DuplicatesDiscarded,
            InvalidRecordsExcluded: batch.InvalidRecordsExcluded,
            ZeroQuantityRecordsExcluded: aggregation.ZeroQuantityExcluded,
            AvailableRecords: aggregation.Categories.Sum(static c => c.AvailableRecordCount),
            Warnings: batch.Warnings,
            IsStale: lookup.IsStale,
            DataFetchedAtUtc: batch.FetchedAtUtc,
            Query: query,
            IsComplete: batch.IsComplete);

        return new InventoryReport(clock.GetUtcNow(), aggregation.Categories, statistics);
    }

    private async Task<SanitizedInventoryBatch> FetchAndSanitizeAsync(CancellationToken cancellationToken)
    {
        var retrieved = await source.GetAllAsync(cancellationToken);
        var sanitized = RecordSanitizer.Sanitize(retrieved.Records);

        // Surface an incomplete dataset first so it survives the warning cap and is visible to the caller, not only in the logs.
        List<string> warnings = [];
        if (!retrieved.IsComplete)
        {
            warnings.Add(
                $"Incomplete dataset: the upstream reported {retrieved.ReportedTotalRecords} records but " +
                $"{retrieved.Records.Count + retrieved.DuplicatesDiscarded} were received; figures reflect only the records received.");
        }

        warnings.AddRange(sanitized.Problems.Take(MaxWarnings));

        return new SanitizedInventoryBatch(
            Records: sanitized.Records,
            RecordsRetrieved: retrieved.Records.Count,
            DuplicatesDiscarded: retrieved.DuplicatesDiscarded,
            InvalidRecordsExcluded: sanitized.Problems.Count,
            Warnings: warnings,
            FetchedAtUtc: clock.GetUtcNow(),
            IsComplete: retrieved.IsComplete);
    }
}
