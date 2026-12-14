using InventoryAggregation.Api.Aggregation;
using InventoryAggregation.Api.Domain;

namespace InventoryAggregation.Api.Reporting;

/// <summary>
/// Defines the application service responsible for retrieving, caching, and aggregating inventory reports.
/// </summary>
public interface IInventoryReportService
{
    /// <summary>Gets the cached inventory report or builds a fresh report from the upstream dataset.</summary>
    /// <param name="query">Optional filtering and sorting criteria applied to the aggregated categories.</param>
    /// <param name="cancellationToken">Cancels report retrieval and construction.</param>
    /// <returns>The complete inventory report.</returns>
    /// <exception cref="Inventory.InventoryDataException">The dataset could not be retrieved completely and consistently.</exception>
    Task<InventoryReport> GetReportAsync(ReportQuery? query = null, CancellationToken cancellationToken = default);
}
