using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace InventoryAggregation.Tests.Inventory;

/// <summary>What the source does when the records received do not add up to the total the upstream reported.</summary>
public class PagedInventoryRecordSourceCompletenessTests
{
    private static PagedInventoryRecordSource Create(IInventoryPageClient client, int pageSize = 25) =>
        new(
            client,
            Options.Create(new InventoryApiOptions
            {
                BaseUrl = "https://inventory.test/",
                ApiKey = "key",
                PageSize = pageSize,
                MaxConcurrentRequests = 4,
                MaxPages = 100,
                MaxPageAttempts = 3,
            }),
            NullLogger<PagedInventoryRecordSource>.Instance);

    [Fact]
    public async Task GetAllAsync_AConsistentDataset_IsComplete()
    {
        var client = new FakePageClient((page, size, _) => TestData.DatasetPage(60, size, page));

        var result = await Create(client).GetAllAsync(Ct.Token);

        Assert.True(result.IsComplete);
        Assert.Equal(60, result.ReportedTotalRecords);
        Assert.Equal(60, result.Records.Count);
    }

    [Fact]
    public async Task GetAllAsync_AShortPage_ReadsEverythingElse_DoesNotRetry_AndIsFlaggedIncomplete()
    {
        // Page 2 should hold 25 records but holds 1 (id 26); pages 1 and 3 are fine.
        var client = new FakePageClient((page, size, _) =>
            page == 2 ? TestData.Page(2, 25, 3, 60, TestData.Raw(26)) : TestData.DatasetPage(60, size, page));

        var result = await Create(client).GetAllAsync(Ct.Token);

        Assert.False(result.IsComplete);
        Assert.Equal(60, result.ReportedTotalRecords);
        Assert.Equal(36, result.Records.Count);                        // 25 + 1 + 10
        Assert.Equal(1, client.Calls.Count(c => c.Page == 2));         // accepted as-is: no re-fetch
        Assert.Equal([1, 2, 3], client.Calls.Select(c => c.Page).Order());   // every page was still read
    }

    [Fact]
    public async Task GetAllAsync_IdenticalDuplicates_StillCountTowardsTheReportedTotal()
    {
        var (r1, r2, r3) = (TestData.Raw(1), TestData.Raw(2), TestData.Raw(3));
        var client = new FakePageClient((page, _, _) => page == 1
            ? TestData.Page(1, 2, 2, 4, r1, r2)
            : TestData.Page(2, 2, 2, 4, r2, r3));

        var result = await Create(client, pageSize: 2).GetAllAsync(Ct.Token);

        Assert.Equal(1, result.DuplicatesDiscarded);
        Assert.Equal(3, result.Records.Count);
        Assert.True(result.IsComplete);   // 3 unique + 1 duplicate = the 4 the upstream reported
    }
}
