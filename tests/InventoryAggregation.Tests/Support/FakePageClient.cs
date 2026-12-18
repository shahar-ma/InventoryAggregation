namespace InventoryAggregation.Tests.Support;

using System.Collections.Concurrent;
using InventoryAggregation.Api.Inventory;

/// <summary>In-memory <see cref="IInventoryPageClient"/>: no HTTP involved. The responder gets (page, requestedPageSize, attemptForThatPage).</summary>
/// <param name="responder">
/// Callback invoked to build each <see cref="InventoryPage"/>, receiving the 1-based page number, requested page
/// size, and 1-based attempt count for that page.
/// </param>
/// <param name="latency">
/// Optional artificial delay awaited before invoking <paramref name="responder"/>.
/// </param>
internal sealed class FakePageClient(Func<int, int, int, InventoryPage> responder, TimeSpan? latency = null) : IInventoryPageClient
{
    private readonly ConcurrentQueue<(int Page, int PageSize)> calls = new();
    private readonly ConcurrentDictionary<int, int> attempts = new();
    private int inFlight;
    private int maxInFlight;

    /// <summary>
    /// Gets the recorded page and page-size pairs requested from this client.
    /// </summary>
    public IReadOnlyCollection<(int Page, int PageSize)> Calls => calls;

    /// <summary>
    /// Gets the peak number of concurrent <see cref="GetPageAsync"/> executions observed across calls.
    /// </summary>
    public int MaxInFlight => Volatile.Read(ref maxInFlight);

    /// <summary>
    /// Simulates fetching a single inventory page after optional latency and delegates result creation to the configured responder.
    /// </summary>
    /// <param name="page">The one-based page number requested.</param>
    /// <param name="pageSize">The requested page size.</param>
    /// <param name="cancellationToken">A token used to observe cancellation before or during simulated delay.</param>
    /// <returns>The <see cref="InventoryPage"/> produced by the responder for the requested page and attempt.</returns>
    public async Task<InventoryPage> GetPageAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        calls.Enqueue((page, pageSize));
        var attempt = attempts.AddOrUpdate(page, 1, static (_, n) => n + 1);
        TrackConcurrency(Interlocked.Increment(ref inFlight));

        try
        {
            if (latency is { } delay)
            {
                await Task.Delay(delay, cancellationToken);
            }

            return responder(page, pageSize, attempt);
        }
        finally
        {
            Interlocked.Decrement(ref inFlight);
        }
    }

    private void TrackConcurrency(int current)
    {
        int snapshot;
        do
        {
            snapshot = Volatile.Read(ref maxInFlight);
            if (current <= snapshot)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref maxInFlight, current, snapshot) != snapshot);
    }
}
