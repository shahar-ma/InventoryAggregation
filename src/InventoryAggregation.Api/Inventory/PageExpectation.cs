namespace InventoryAggregation.Api.Inventory;

/// <summary>What the first page promised about the dataset; every later page must agree with it.</summary>
/// <param name="PageSize">The page size the server actually used.</param>
/// <param name="TotalPages">The total number of pages.</param>
/// <param name="TotalRecords">The total number of records.</param>
internal sealed record PageExpectation(int PageSize, int TotalPages, int TotalRecords);
