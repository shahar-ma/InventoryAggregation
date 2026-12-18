namespace InventoryAggregation.Api.Inventory;

using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Api.Infrastructure;
using Microsoft.Extensions.Options;

/// <summary>
/// Walks every page of the upstream API and returns what it received, failing only when the read itself cannot be trusted.
/// Knows about pagination, not about HTTP (that is <see cref="IInventoryPageClient"/>) and not about aggregation.
/// </summary>
/// <remarks>
/// <para>
/// <b>Fails the read</b> (after the bounded re-fetches in <see cref="InventoryApiOptions.MaxPageAttempts"/>): a page that
/// echoes the wrong page number, reports a negative total, an invalid page size, a <c>totalPages</c> that does not match
/// <c>totalRecords</c>, or totals that drift between pages; conflicting duplicate ids (unless
/// <see cref="InventoryApiOptions.AllowLenientDuplicates"/>); more pages than <see cref="InventoryApiOptions.MaxPages"/>;
/// and any transport, timeout or unreadable-body failure from the client.
/// </para>
/// <para>
/// <b>Reports but does not fail</b>: a page holding fewer or more records than its position implies. Every page is still read so
/// the statistics (including invalid-record counts) reflect everything the upstream returned. The mismatch is logged as a
/// warning, and <see cref="RetrievedInventory.IsComplete"/> turns <see langword="false"/> so callers can see that figures may be
/// missing data.
/// </para>
/// The whole walk is bounded by <see cref="InventoryApiOptions.OverallTimeout"/>.
/// </remarks>
/// <param name="client">Fetches one page from the upstream.</param>
/// <param name="options">Paging, deadline and duplicate-handling settings.</param>
/// <param name="logger">Logger for validation retries and duplicate resolution.</param>
public sealed class PagedInventoryRecordSource(
    IInventoryPageClient client,
    IOptions<InventoryApiOptions> options,
    ILogger<PagedInventoryRecordSource> logger) : IInventoryRecordSource
{
    /// <summary>Fetches every page and returns the de-duplicated dataset.</summary>
    /// <param name="cancellationToken">Cancels page retrieval.</param>
    /// <returns>The raw dataset (de-duplicated), the number of identical duplicates discarded, and the total the upstream reported.</returns>
    /// <exception cref="InventoryDataException">The upstream response is inconsistent or unreadable, exceeds configured limits, or the overall deadline passes.</exception>
    public async Task<RetrievedInventory> GetAllAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;

        using var deadlineCts = settings.OverallTimeout > TimeSpan.Zero
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
            : null;

        deadlineCts?.CancelAfter(settings.OverallTimeout);

        var effectiveToken = deadlineCts?.Token ?? cancellationToken;

        try
        {
            var first = await FetchPageAsync(1, settings.PageSize, expected: null, settings.MaxPageAttempts, effectiveToken);

            if (first.TotalPages > settings.MaxPages)
            {
                throw new InventoryDataException(
                    InventoryDataFailure.InvalidResponse,
                    $"The inventory API reports {first.TotalPages} pages, which exceeds the configured safety limit of {settings.MaxPages}.");
            }

            var expectation = new PageExpectation(first.PageSize, first.TotalPages, first.TotalRecords);
            var pages = new InventoryPage[Math.Max(1, first.TotalPages)];
            pages[0] = first;

            await Parallel.ForEachAsync(
                Enumerable.Range(2, Math.Max(0, first.TotalPages - 1)),
                new ParallelOptions { MaxDegreeOfParallelism = settings.MaxConcurrentRequests, CancellationToken = effectiveToken },
                async (page, token) =>
                {
                    pages[page - 1] = await FetchPageAsync(page, expectation.PageSize, expectation, settings.MaxPageAttempts, token);
                });

            var retrieved = Deduplicate([.. pages.SelectMany(static p => p.Records)], settings.AllowLenientDuplicates) with
            {
                ReportedTotalRecords = first.TotalRecords,
            };
            logger.LogRetrievedRecords(retrieved.Records.Count, pages.Length, retrieved.DuplicatesDiscarded);
            return retrieved;
        }
        catch (OperationCanceledException ex) when (deadlineCts is not null && deadlineCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new InventoryDataException(
                InventoryDataFailure.Timeout,
                $"Retrieving all inventory pages exceeded the overall timeout of {settings.OverallTimeout}.",
                ex);
        }
    }

    /// <summary>
    /// Ids are documented as unique. An identical repeat is always discarded and counted. Two different records with the
    /// same id mean we cannot know which is right: <see cref="DuplicatePolicy.Fail"/> aborts the retrieval,
    /// <see cref="DuplicatePolicy.KeepLatest"/> keeps the record updated most recently (the first seen on a tie) and logs it.
    /// </summary>
    /// <param name="records">Every record received, in page order.</param>
    /// <param name="allowLenientDuplicates">What to do with conflicting duplicates.</param>
    /// <returns>The unique records and the number of duplicates dropped.</returns>
    /// <exception cref="InventoryDataException">Conflicting duplicates were found and <paramref name="allowLenientDuplicates"/> is <c>false</c>.</exception>
    private static RetrievedInventory Deduplicate(List<RawInventoryRecord?> records, bool allowLenientDuplicates)
    {
        var entriesById = new Dictionary<long, (RawInventoryRecord Record, int OutputIndex)>();
        var output = new List<RawInventoryRecord?>(records.Count);
        var duplicates = 0;

        foreach (var record in records)
        {
            if (record is null || record.Id is null)
            {
                output.Add(record);
                continue;
            }

            var id = record.Id.Value;
            if (!entriesById.TryGetValue(id, out var entry))
            {
                entriesById[id] = (record, output.Count);
                output.Add(record);
                continue;
            }

            duplicates++;
            var winner = ResolveDuplicate(id, entry.Record, record, allowLenientDuplicates);
            if (!ReferenceEquals(winner, entry.Record))
            {
                entriesById[id] = (winner, entry.OutputIndex);
                output[entry.OutputIndex] = winner;
            }
        }

        return new RetrievedInventory(output, duplicates);
    }

    /// <summary>
    /// Resolves a duplicate record sharing <paramref name="id"/>: returns <paramref name="existing"/> when
    /// <paramref name="incoming"/> is identical, throws when <paramref name="allowLenientDuplicates"/> is
    /// <see langword="false"/>, and otherwise picks the record with the later
    /// <see cref="RawInventoryRecord.LastUpdated"/> (keeping <paramref name="existing"/> on ties)[cite: 2, 3].
    /// </summary>
    /// <param name="id">The shared item identifier.</param>
    /// <param name="existing">The record currently retained for <paramref name="id"/>.</param>
    /// <param name="incoming">The later-seen duplicate record for <paramref name="id"/>.</param>
    /// <param name="allowLenientDuplicates">Whether conflicting duplicates may be resolved instead of failing[cite: 2].</param>
    /// <returns>The record that should be kept for <paramref name="id"/>.</returns>
    /// <exception cref="InventoryDataException">
    /// Conflicting records were found for <paramref name="id"/> and <paramref name="allowLenientDuplicates"/> is
    /// <see langword="false"/>[cite: 2].
    /// </exception>
    private static RawInventoryRecord ResolveDuplicate(
        long id,
        RawInventoryRecord existing,
        RawInventoryRecord incoming,
        bool allowLenientDuplicates)
    {
        if (existing == incoming)
        {
            return existing;
        }

        if (!allowLenientDuplicates)
        {
            throw new InventoryDataException(
                InventoryDataFailure.InvalidResponse,
                $"The inventory API returned conflicting records for id {id}.");
        }

        return incoming.LastUpdated > existing.LastUpdated ? incoming : existing;
    }

    /// <summary>Fetches one page, re-fetching up to <paramref name="maxAttempts"/> times while its content fails validation.</summary>
    /// <param name="page">The one-based page number.</param>
    /// <param name="requestedPageSize">The page size to request.</param>
    /// <param name="expected">What the first page promised, or <see langword="null"/> when fetching the first page itself.</param>
    /// <param name="maxAttempts">How many times to fetch before giving up.</param>
    /// <param name="cancellationToken">Cancels the fetch.</param>
    /// <returns>A page that passed validation.</returns>
    /// <exception cref="InventoryDataException">The page still fails validation after the last attempt.</exception>
    private async Task<InventoryPage> FetchPageAsync(
        int page,
        int requestedPageSize,
        PageExpectation? expected,
        int maxAttempts,
        CancellationToken cancellationToken)
    {
        string lastProblem = "Unknown";
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var result = await client.GetPageAsync(page, requestedPageSize, cancellationToken);
            var problem = result.Validate(page, requestedPageSize, expected);

            if (problem is null)
            {
                return result;
            }

            lastProblem = problem;
            logger.LogPageFailedValidation(page, attempt, maxAttempts, lastProblem);
        }

        throw new InventoryDataException(
            InventoryDataFailure.InvalidResponse,
            $"Page {page} failed validation after {maxAttempts} attempt(s): {lastProblem}.");
    }
}
