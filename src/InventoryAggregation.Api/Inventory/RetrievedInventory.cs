using InventoryAggregation.Api.Domain;

namespace InventoryAggregation.Api.Inventory;

/// <summary>The complete, de-duplicated dataset as retrieved from upstream (records are still unvalidated).</summary>
/// <param name="Records">The unique records, in page order. Entries may be <see langword="null"/> or incomplete; the sanitizer reports them.</param>
/// <param name="DuplicatesDiscarded">How many repeated records were dropped during de-duplication.</param>
/// <param name="ReportedTotalRecords">
/// The total the upstream said exists (<c>totalRecords</c>), or <see langword="null"/> when unknown. Compared with the number
/// of records actually received to tell the caller whether the dataset is complete.
/// </param>
public sealed record RetrievedInventory(
    IReadOnlyList<RawInventoryRecord?> Records,
    int DuplicatesDiscarded,
    int? ReportedTotalRecords = null);