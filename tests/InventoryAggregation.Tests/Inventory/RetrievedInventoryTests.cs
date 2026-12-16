using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;

namespace InventoryAggregation.Tests.Inventory;

public class RetrievedInventoryTests
{
    [Fact]
    public void IsComplete_WhenTheUpstreamReportedNoTotal_IsTrue() =>
        Assert.True(new RetrievedInventory(TestData.Records(3), 0).IsComplete);

    [Theory]
    [InlineData(3, 0, 3, true)]
    [InlineData(3, 2, 5, true)]    // discarded duplicates still count as received
    [InlineData(3, 0, 5, false)]   // fewer records than the upstream reported
    [InlineData(3, 0, 2, false)]   // more records than the upstream reported
    public void IsComplete_ComparesRecordsReceivedWithTheReportedTotal(int unique, int duplicates, int reported, bool expected) =>
        Assert.Equal(expected, new RetrievedInventory(TestData.Records(unique), duplicates, reported).IsComplete);
}
