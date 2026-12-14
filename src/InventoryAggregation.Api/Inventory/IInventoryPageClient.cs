namespace InventoryAggregation.Api.Inventory;

/// <summary>Talks HTTP to the Inventory API, one page per call. Throws <see cref="InventoryDataException"/> on any failure.</summary>
public interface IInventoryPageClient
{
    /// <summary>Retrieves one page of inventory records from the upstream API.</summary>
    /// <param name="page">The one-based page number to retrieve.</param>
    /// <param name="pageSize">The requested number of records per page.</param>
    /// <param name="cancellationToken">Cancels the HTTP request.</param>
    /// <returns>The page and its pagination metadata.</returns>
    /// <exception cref="InventoryDataException">The page could not be retrieved or its response could not be read.</exception>
    Task<InventoryPage> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken);
}
