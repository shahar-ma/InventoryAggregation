namespace InventoryAggregation.Tests.Contracts;

using System.Text.Json;
using InventoryAggregation.Api.Contracts;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Tests.Support;

/// <summary>
/// Unit tests for <see cref="InventoryReportMapper"/> verifying how completeness metadata is mapped and serialized.
/// </summary>
public class InventoryReportMapperCompletenessTests
{
    /// <summary>
    /// Verifies that <see cref="InventoryReportMapper.ToResponse"/> copies the report completeness flag to the response summary.
    /// </summary>
    /// <param name="isComplete">The completeness flag value on the source report.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToResponseCarriesTheCompletenessFlagIntoTheSummary(bool isComplete) =>
    Assert.Equal(isComplete, InventoryReportMapper.ToResponse(ReportWith(isComplete)).Summary.IsComplete);

    /// <summary>
    /// Verifies that JSON serialization emits the completeness flag under the <c>isComplete</c> property name.
    /// </summary>
    [Fact]
    public void ToResponseSerialisesTheFlagAsIsComplete()
    {
        var response = InventoryReportMapper.ToResponse(ReportWith(isComplete: false));

        var json = JsonSerializer.Serialize(response, TestData.JsonSerializerWebOptions);

        Assert.Contains("\"isComplete\":false", json);
    }

    private static InventoryReport ReportWith(bool isComplete) =>
                new(TestData.T0, [], new ReportStatistics(0, 0, 0, 0, 0, [], IsComplete: isComplete));
}
