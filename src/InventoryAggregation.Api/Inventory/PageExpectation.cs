namespace InventoryAggregation.Api.Inventory;

/// <summary>
/// 
/// </summary>
/// <param name="PageSize"></param>
/// <param name="TotalPages"></param>
/// <param name="TotalRecords"></param>
internal sealed record PageExpectation(int PageSize, int TotalPages, int TotalRecords);
