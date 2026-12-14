using InventoryAggregation.Api.Reporting;
using InventoryAggregation.Tests.Support;
using System.Diagnostics.CodeAnalysis;

namespace InventoryAggregation.Tests.Reporting;

[ExcludeFromCodeCoverage]
internal static class ReportCacheExtensions
{
    internal static async Task AssertDisposed(this ReportCache cache, SanitizedInventoryBatch batch)
    {
        await Assert.ThrowsAsync<ObjectDisposedException>(
                    () => cache.GetOrCreateAsync(_ => Task.FromResult(batch), Ct.Token));
    }

    internal static async Task AssertOperationCanceled(this ReportCache cache, SanitizedInventoryBatch batch, CancellationToken token)
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => cache.GetOrCreateAsync(_ => Task.FromResult(batch), token));
    }
}