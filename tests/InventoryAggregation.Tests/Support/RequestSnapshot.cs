namespace InventoryAggregation.Tests.Support;

/// <summary>Snapshot of a captured HTTP request's URI and headers.</summary>
/// <param name="Uri">The request URI.</param>
/// <param name="Headers">The captured request headers.</param>
internal sealed record RequestSnapshot(Uri Uri, IReadOnlyDictionary<string, string> Headers);
