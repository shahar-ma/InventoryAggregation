namespace InventoryAggregation.Api.Aggregation;

using InventoryAggregation.Api.Domain;

/// <summary>Turns validated inventory records into per-category figures. Implementations must be free of I/O.</summary>
public interface IInventoryAggregator
{
    /// <summary>Groups available records by category and calculates each category's totals and latest record.</summary>
    /// <param name="records">The validated inventory records to aggregate.</param>
    /// <param name="query">Optional filtering and sorting parameters.</param>
    /// <returns>The category aggregates and the number of zero-quantity records excluded.</returns>
    AggregationResult Aggregate(IEnumerable<InventoryRecord> records, ReportQuery? query = null);
}
