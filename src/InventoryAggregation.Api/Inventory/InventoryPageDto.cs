using InventoryAggregation.Api.Domain;

namespace InventoryAggregation.Api.Inventory;

/// <summary>Wire format of <c>GET /api/records</c>. Envelope fields are nullable so a missing one is detectable.</summary>
/// <param name="Records">The raw inventory records returned on the current page.</param>
/// <param name="Page">The one-based index of the returned page.</param>
/// <param name="PageSize">The number of records per page used by the upstream API.</param>
/// <param name="TotalPages">The total number of pages available across the dataset.</param>
/// <param name="TotalRecords">The total number of records reported across all pages.</param> 
internal sealed record InventoryPageDto(
    List<RawInventoryRecord?>? Records,
    int? Page,
    int? PageSize,
    int? TotalPages,
    int? TotalRecords);
