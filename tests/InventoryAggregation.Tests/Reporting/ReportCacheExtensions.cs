namespace InventoryAggregation.Tests.Reporting;

using System.Diagnostics.CodeAnalysis;
using InventoryAggregation.Api.Reporting;
using InventoryAggregation.Tests.Support;

/// <summary>
/// Provides shared assertions for verifying <see cref="ReportCache"/>
/// behavior in disposal and cancellation scenarios.
/// </summary>
[ExcludeFromCodeCoverage]
internal static class ReportCacheExtensions
{
    /// <summary>
    /// Asserts that calling <see cref="ReportCache.GetOrCreateAsync"/>
    /// on a disposed cache throws an
    /// <see cref="ObjectDisposedException"/>.
    /// </summary>
    /// <param name="cache">
    /// The disposed cache under test.
    /// </param>
    /// <param name="batch">
    /// The batch that the value factory would return if the cache
    /// accepted the operation.
    /// </param>
    /// <returns>
    /// A task that completes when the expected exception is thrown.
    /// The task faults if the operation completes normally or throws
    /// a different exception type.
    /// </returns>
    internal static async Task AssertDisposedAsync(this ReportCache cache, SanitizedInventoryBatch batch)
    {
        await Assert.ThrowsAsync<ObjectDisposedException>(() => cache.GetOrCreateAsync(_ => Task.FromResult(batch), Ct.Token)).ConfigureAwait(false);
    }

    /// <summary>
    /// Asserts that calling <see cref="ReportCache.GetOrCreateAsync"/>
    /// with a canceled token throws an
    /// <see cref="OperationCanceledException"/> or a derived exception,
    /// such as <see cref="TaskCanceledException"/>.
    /// </summary>
    /// <param name="cache">
    /// The cache under test.
    /// </param>
    /// <param name="batch">
    /// The batch that the value factory would return if the operation
    /// were not canceled.
    /// </param>
    /// <param name="token">
    /// The cancellation token expected to cancel the operation.
    /// </param>
    /// <returns>
    /// A task that completes when the expected cancellation exception
    /// is thrown. The task faults if the operation completes normally
    /// or throws an unrelated exception type.
    /// </returns>
    internal static async Task AssertOperationCanceledAsync(this ReportCache cache, SanitizedInventoryBatch batch, CancellationToken token)
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetOrCreateAsync(_ => Task.FromResult(batch), token)).ConfigureAwait(false);
    }
}