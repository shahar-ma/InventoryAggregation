namespace InventoryAggregation.Tests.Benchmarks;

using System.Security.Cryptography;
using BenchmarkDotNet.Attributes;
using InventoryAggregation.Api.Aggregation;
using InventoryAggregation.Api.Domain;

/// <summary>Cost of the pure transformation (no I/O) as the dataset grows: sanitize, aggregate, and both together.</summary>
[MemoryDiagnoser]
internal sealed class AggregationBenchmarks
{
    private static readonly string[] Categories = ["Electronics", "Furniture", "Grocery", "Hardware", "Office", "Toys"];

    private readonly InventoryAggregator aggregator = new();
    private RawInventoryRecord[] raw = [];
    private InventoryRecord[] valid = [];

    /// <summary>
    /// Gets or sets the number of synthetic inventory records generated for each benchmark run.
    /// </summary>
    [Params(1_000, 100_000)]
    public int RecordCount { get; set; }

    /// <summary>
    /// Generates synthetic raw and sanitized inventory datasets before benchmark execution.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        var epoch = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        decimal randValue = RandomNumberGenerator.GetInt32(int.MaxValue) / (decimal)int.MaxValue;

        raw = [
            .. Enumerable.Range(1, RecordCount)
            .Select(i => new RawInventoryRecord(
                i,
                $"Item {i}",
                Categories[RandomNumberGenerator.GetInt32(Categories.Length)],
                Math.Round((randValue * 500m) + 1m, 2),
                RandomNumberGenerator.GetInt32(0, 50),
                epoch.AddMinutes(RandomNumberGenerator.GetInt32(0, 500_000)))),
        ];

        valid = [.. RecordSanitizer.Sanitize(raw).Records];
    }

    /// <summary>
    /// Benchmarks sanitizing the generated raw inventory records.
    /// </summary>
    /// <returns>The count of valid sanitized records produced.</returns>
    [Benchmark]
    public int Sanitize() => RecordSanitizer.Sanitize(raw).Records.Count;

    /// <summary>
    /// Benchmarks aggregating pre-sanitized inventory records into categories.
    /// </summary>
    /// <returns>The number of aggregated categories produced.</returns>
    [Benchmark]
    public int Aggregate() => aggregator.Aggregate(valid).Categories.Count;

    /// <summary>
    /// Benchmarks running sanitization followed immediately by aggregation on raw input records.
    /// </summary>
    /// <returns>The number of aggregated categories produced.</returns>
    [Benchmark]
    public int SanitizeAndAggregate() => aggregator.Aggregate(RecordSanitizer.Sanitize(raw).Records).Categories.Count;
}
