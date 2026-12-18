namespace InventoryAggregation.Api.Aggregation;

using InventoryAggregation.Api.Domain;

/// <summary>
/// Represents the outcome of validating and sanitizing a collection of raw inventory records.
/// </summary>
/// <param name="Records">The valid, normalized inventory records that passed all validation checks.</param>
/// <param name="Problems">Diagnostic descriptions of validation failures encountered for excluded records.</param>
public sealed record SanitizationResult(IReadOnlyList<InventoryRecord> Records, IReadOnlyList<string> Problems);
