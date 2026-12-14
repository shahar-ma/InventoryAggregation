namespace InventoryAggregation.Api.Configuration;

/// <summary>How to resolve two upstream records that share an id but differ in content.</summary>
public enum DuplicatePolicy
{
    /// <summary>
    /// Fail the whole retrieval. Ids are documented as unique, so a conflict means the upstream data cannot be trusted
    /// and we refuse to guess which record is right (fail-closed, the default).
    /// </summary>
    Fail,

    /// <summary>
    /// Keep the record with the latest <c>lastUpdated</c> (the first one seen on a tie) and log the conflict. Trades strictness for
    /// availability: one bad record no longer takes the whole endpoint down.
    /// </summary>
    KeepLatest,
}
