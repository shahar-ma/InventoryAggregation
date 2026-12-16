using System.Text.Json;
using InventoryAggregation.Api.Contracts;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Tests.Support;

namespace InventoryAggregation.Tests.Contracts;

public class InventoryReportMapperCompletenessTests
{
    private static InventoryReport ReportWith(bool isComplete) =>
        new(TestData.T0, [], new ReportStatistics(0, 0, 0, 0, 0, [], IsComplete: isComplete));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToResponse_CarriesTheCompletenessFlagIntoTheSummary(bool isComplete) =>
        Assert.Equal(isComplete, InventoryReportMapper.ToResponse(ReportWith(isComplete)).Summary.IsComplete);

    [Fact]
    public void ToResponse_SerialisesTheFlagAsIsComplete()
    {
        var response = InventoryReportMapper.ToResponse(ReportWith(isComplete: false));

        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Contains("\"isComplete\":false", json);
    }
}
