namespace InventoryAggregation.Api.Reporting;

/// <summary>Result of a cache lookup, indicating whether a stale snapshot was served as a fallback.</summary>
/// <param name="Batch">The cached or newly retrieved sanitized dataset.</param>
/// <param name="IsStale"><c>true</c> if the batch came from an expired entry within <c>MaxStale</c>; otherwise <c>false</c>.</param>
public sealed record CacheLookupResult(SanitizedInventoryBatch Batch, bool IsStale);
