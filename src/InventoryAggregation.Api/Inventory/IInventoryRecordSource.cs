namespace InventoryAggregation.Api.Inventory;

/// <summary>
/// Produces the whole dataset it could read, or throws <see cref="InventoryDataException"/> when the read cannot be trusted.
/// A dataset that arrived with fewer or more records than the upstream reported is returned, never silently: see
/// <see cref="RetrievedInventory.IsComplete"/>.
/// </summary>
public interface IInventoryRecordSource
{
    /// <summary>Retrieves and de-duplicates the complete upstream dataset.</summary>
    /// <param name="cancellationToken">Cancels retrieval of the dataset.</param>
    /// <returns>The retrieved raw records, the number of identical duplicates discarded, and the total the upstream reported.</returns>
    /// <exception cref="InventoryDataException">The upstream data could not be read or is structurally inconsistent.</exception>
    Task<RetrievedInventory> GetAllAsync(CancellationToken cancellationToken);
}
