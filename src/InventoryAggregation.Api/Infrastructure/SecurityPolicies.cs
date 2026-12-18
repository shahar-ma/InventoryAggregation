namespace InventoryAggregation.Api.Infrastructure;

/// <summary>Authorization policy names used by the API.</summary>
public static class SecurityPolicies
{
    /// <summary>Policy required to read aggregated inventory reports.</summary>
    public const string InventoryRead = "InventoryRead";
}