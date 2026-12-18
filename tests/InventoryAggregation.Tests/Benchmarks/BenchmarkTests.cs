namespace InventoryAggregation.Tests.Benchmarks;

using System.Diagnostics.CodeAnalysis;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.NoEmit;

/// <summary>
/// Tests and opt-in runner verifying correctness and execution of the aggregation and pagination benchmarks.
/// </summary>
public class BenchmarkTests
{
    /// <summary>Gets a value indicating whether the <c>INVENTORY_RUN_BENCHMARKS</c> environment variable is enabled.</summary>
    /// <remarks>Opt-in switch: the real measurement run is slow, so it only happens when explicitly requested.</remarks>
    public static bool RunBenchmarks =>
        string.Equals(Environment.GetEnvironmentVariable("INVENTORY_RUN_BENCHMARKS"), "true", StringComparison.OrdinalIgnoreCase);

    // The two facts below always run: they keep the benchmark code compiling AND correct, so a benchmark can never silently measure the wrong thing.

    /// <summary>
    /// Verifies that <see cref="AggregationBenchmarks"/> methods return valid and consistent counts.
    /// </summary>
    [Fact]
    public void AggregationBenchmarksComputeCorrectResults()
    {
        var benchmarks = new AggregationBenchmarks { RecordCount = 2_000 };
        benchmarks.Setup();

        Assert.Equal(2_000, benchmarks.Sanitize());
        Assert.InRange(benchmarks.Aggregate(), 1, 6);
        Assert.Equal(benchmarks.Aggregate(), benchmarks.SanitizeAndAggregate());
    }

    /// <summary>
    /// Verifies that <see cref="PagedFetchBenchmarks.FetchAllPagesAsync"/> retrieves all expected records.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task PagedFetchBenchmarkRetrievesTheWholeDataset()
    {
        var benchmarks = new PagedFetchBenchmarks { Concurrency = 4 };
        benchmarks.Setup();

        Assert.Equal(PagedFetchBenchmarks.TotalRecords, await benchmarks.FetchAllPagesAsync());
    }

    /// <summary>
    /// Runs the BenchmarkDotNet suite in-process. Opt in with INVENTORY_RUN_BENCHMARKS=true and use a Release build
    /// (numbers from a Debug build are meaningless). Results are printed to the console and written to BenchmarkDotNet.Artifacts/.
    /// </summary>
    [Fact(Skip = "Opt-in: set INVENTORY_RUN_BENCHMARKS=true and run a Release build (see README).", SkipUnless = nameof(RunBenchmarks))]
    [ExcludeFromCodeCoverage]
    public void RunBenchmarkSuite()
    {
        IConfig config = ManualConfig.CreateEmpty()
            .AddJob(Job.ShortRun.WithToolchain(InProcessNoEmitToolchain.Instance))
            .AddLogger(ConsoleLogger.Default)
            .AddColumnProvider(DefaultColumnProviders.Instance)
            .AddDiagnoser(MemoryDiagnoser.Default)
            .WithOptions(ConfigOptions.DisableOptimizationsValidator);

        foreach (var benchmarkType in new[] { typeof(AggregationBenchmarks), typeof(PagedFetchBenchmarks) })
        {
            var summary = BenchmarkRunner.Run(benchmarkType, config);

            Assert.False(summary.HasCriticalValidationErrors);
            Assert.NotEmpty(summary.Reports);
        }
    }
}
