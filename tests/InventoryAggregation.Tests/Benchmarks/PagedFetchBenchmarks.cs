namespace InventoryAggregation.Tests.Benchmarks;

using BenchmarkDotNet.Attributes;
using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// Pagination cost against a simulated 2 ms-per-page upstream (40 pages): shows what the bounded parallelism buys over
/// fetching sequentially.
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1515 // Consider making public types internal
public class PagedFetchBenchmarks
#pragma warning restore CA1515 // Consider making public types internal
{
    /// <summary>
    /// Total number of simulated inventory records across all benchmark pages.
    /// </summary>
    public const int TotalRecords = 25 * 40;

    private PagedInventoryRecordSource source = null!;

    /// <summary>
    /// Gets or sets the maximum number of concurrent page requests used during the benchmark.
    /// </summary>
    [Params(1, 4, 8)]
    public int Concurrency { get; set; }

    /// <summary>
    /// Benchmarks fetching all pages from <see cref="PagedInventoryRecordSource"/>.
    /// </summary>
    /// <returns>The total number of records retrieved across all pages.</returns>
    [Benchmark]
    public async Task<int> FetchAllPagesAsync() => (await source.GetAllAsync(CancellationToken.None).ConfigureAwait(false)).Records.Count;

    /// <summary>
    /// Initializes the simulated paged client, options, and record source prior to benchmarking.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        var client = new FakePageClient(
            (page, size, _) => TestData.DatasetPage(TotalRecords, size, page),
            latency: TimeSpan.FromMilliseconds(2));
        var options = Options.Create(new InventoryApiOptions
        {
            BaseUrl = "https://inventory.test/",
            ApiKey = "benchmark",
            MaxConcurrentRequests = Concurrency,
        });
        source = new PagedInventoryRecordSource(client, options, NullLogger<PagedInventoryRecordSource>.Instance);
    }
}
