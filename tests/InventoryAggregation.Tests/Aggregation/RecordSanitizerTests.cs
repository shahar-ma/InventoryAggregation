namespace InventoryAggregation.Tests.Aggregation;

using System.Diagnostics.CodeAnalysis;
using InventoryAggregation.Api.Aggregation;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Tests.Support;

/// <summary>
/// Unit tests for <see cref="RecordSanitizer"/> verifying normalization, validation error reporting, and input guards.
/// </summary>
public class RecordSanitizerTests
{
    /// <summary>
    /// Verifies that valid raw records are converted, trimmed, and normalized to UTC timestamps.
    /// </summary>
    [Fact]
    public void SanitizeConvertsValidRecordsTrimsTextAndNormalisesTimestampToUtc()
    {
        var local = new DateTimeOffset(2026, 10, 15, 14, 30, 0, TimeSpan.FromHours(2));
        var raw = new RawInventoryRecord(7, "  Widget  ", "  Hardware ", 2.50m, 3, local);

        var result = RecordSanitizer.Sanitize([raw]);

        var record = Assert.Single(result.Records);
        Assert.Empty(result.Problems);
        Assert.Equal(new InventoryRecord(7, "Widget", "Hardware", 2.50m, 3, new DateTime(2026, 10, 15, 12, 30, 0, DateTimeKind.Utc)), record);
        Assert.Equal(DateTimeKind.Utc, record.LastUpdatedUtc.Kind);
    }

    /// <summary>
    /// Verifies that invalid or missing field scenarios exclude the record and produce the expected problem message.
    /// </summary>
    /// <param name="scenario">The name of the invalid record scenario under test.</param>
    /// <param name="expectedProblem">The expected diagnostic message explaining why the record was excluded.</param>
    [Theory]
    [InlineData("null", "Record at position 0 (unknown id) excluded: the record is null.")]
    [InlineData("missing-id", "Record at position 0 (unknown id) excluded: id is missing.")]
    [InlineData("missing-name", "Record at position 0 (id 7) excluded: name is missing or blank.")]
    [InlineData("blank-name", "Record at position 0 (id 7) excluded: name is missing or blank.")]
    [InlineData("blank-category", "Record at position 0 (id 7) excluded: category is missing or blank.")]
    [InlineData("missing-price", "Record at position 0 (id 7) excluded: price is missing.")]
    [InlineData("negative-price", "Record at position 0 (id 7) excluded: price is negative.")]
    [InlineData("missing-quantity", "Record at position 0 (id 7) excluded: quantity is missing.")]
    [InlineData("negative-quantity", "Record at position 0 (id 7) excluded: quantity is negative.")]
    [InlineData("missing-timestamp", "Record at position 0 (id 7) excluded: lastUpdated is missing.")]
    public void SanitizeExcludesUntrustworthyRecordsAndExplainsWhy(string scenario, string expectedProblem)
    {
        var result = RecordSanitizer.Sanitize([UntrustworthyRecord(scenario)]);

        Assert.Empty(result.Records);
        Assert.Equal(expectedProblem, Assert.Single(result.Problems));
    }

    /// <summary>
    /// Verifies that zero-quantity records pass sanitization so quantity filtering remains in the aggregator.
    /// </summary>
    [Fact]
    public void SanitizeKeepsZeroQuantityRecordsBecauseExcludingThemIsTheAggregatorsJob()
    {
        var result = RecordSanitizer.Sanitize([Valid() with { Quantity = 0 }]);

        Assert.Single(result.Records);
        Assert.Empty(result.Problems);
    }

    /// <summary>
    /// Verifies that passing a <see langword="null"/> input sequence throws <see cref="ArgumentNullException"/>.
    /// </summary>
    [Fact]
    [ExcludeFromCodeCoverage]
    public void SanitizeRejectsNullInput() =>
    Assert.Throws<ArgumentNullException>(() => RecordSanitizer.Sanitize(null!));

    /// <summary>
    /// Verifies that excluded record messages include the zero-based source index while keeping valid records.
    /// </summary>
    [Fact]
    public void SanitizeReportsThePositionOfEachExcludedRecordAndKeepsTheRest()
    {
        var result = RecordSanitizer.Sanitize([TestData.Raw(1), Valid() with { Price = -1m }, TestData.Raw(3)]);

        Assert.Equal([1L, 3L], result.Records.Select(r => r.Id));
        Assert.Contains("position 1", Assert.Single(result.Problems));
    }

    [ExcludeFromCodeCoverage]
    private static RawInventoryRecord? UntrustworthyRecord(string scenario) => scenario switch
    {
        "null" => null,
        "missing-id" => Valid() with { Id = null },
        "missing-name" => Valid() with { Name = null },
        "blank-name" => Valid() with { Name = "   " },
        "blank-category" => Valid() with { Category = " " },
        "missing-price" => Valid() with { Price = null },
        "negative-price" => Valid() with { Price = -0.01m },
        "missing-quantity" => Valid() with { Quantity = null },
        "negative-quantity" => Valid() with { Quantity = -1 },
        "missing-timestamp" => Valid() with { LastUpdated = null },
        _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown scenario."),
    };

    private static RawInventoryRecord Valid() => TestData.Raw(7, "Hardware", 2.50m, 3, name: "Widget");
}
