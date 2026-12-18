namespace InventoryAggregation.Tests.Inventory;

using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;

/// <summary>
/// Unit tests for <see cref="RetrievedInventory"/> verifying dataset completeness calculation.
/// </summary>
public class RetrievedInventoryTests
{
    /// <summary>
    /// Verifies that <see cref="RetrievedInventory.IsComplete"/> compares unique plus discarded duplicate records against the reported total.
    /// </summary>
    /// <param name="unique">The number of unique records retrieved.</param>
    /// <param name="duplicates">The number of duplicate records discarded.</param>
    /// <param name="reported">The total record count reported by the upstream source.</param>
    /// <param name="expected">The expected value of <see cref="RetrievedInventory.IsComplete"/>.</param>
    [Theory]
    [InlineData(3, 0, 3, true)]
    [InlineData(3, 2, 5, true)] // discarded duplicates still count as received
    [InlineData(3, 0, 5, false)] // fewer records than the upstream reported
    [InlineData(3, 0, 2, false)] // more records than the upstream reported
    public void IsCompleteComparesRecordsReceivedWithTheReportedTotal(int unique, int duplicates, int reported, bool expected) =>
    Assert.Equal(expected, new RetrievedInventory(TestData.Records(unique), duplicates, reported).IsComplete);

    /// <summary>
    /// Verifies that <see cref="RetrievedInventory.IsComplete"/> returns <see langword="true"/> when the upstream reports no total record count.
    /// </summary>
    [Fact]
    public void IsCompleteWhenTheUpstreamReportedNoTotalIsTrue() =>
    Assert.True(new RetrievedInventory(TestData.Records(3), 0).IsComplete);
}
