namespace InventoryAggregation.Api.Endpoints;

using InventoryAggregation.Api.Aggregation;
using InventoryAggregation.Api.Contracts;
using InventoryAggregation.Api.Infrastructure;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Api.Reporting;
using Microsoft.AspNetCore.Http.HttpResults;

/// <summary>Defines HTTP endpoints for querying aggregated inventory reports.</summary>
public static class InventoryEndpoints
{
    /// <summary>Route path for the aggregated inventory categories endpoint.</summary>
    public const string CategoriesRoute = "/api/inventory/categories";

    private static readonly string[] ValidSortNames = Enum.GetNames<QuerySortField>();

    /// <summary>Maps the inventory category report endpoint.</summary>
    /// <param name="routes">The endpoint route builder to add the route to.</param>
    /// <returns>The route builder, for further endpoint configuration.</returns>
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet(CategoriesRoute, GetCategoriesAsync)
            .WithName("GetInventoryCategories")
            .WithTags("Inventory")
            .WithSummary("Get inventory aggregated by category")
            .WithDescription("Returns available inventory grouped by category, with category totals, contributing items, and data-quality statistics. Zero-quantity and invalid records are excluded by default and reported in the summary. Supports optional filtering by category or minimum value, including zero-quantity records, and sorting. Requires a Bearer JWT with the inventory.read scope. A 400 indicates invalid query parameters, 401/403 indicate missing or insufficient credentials, a 502 indicates invalid or inconsistent upstream data, a 503 indicates the upstream service is unavailable, and a 504 indicates it did not respond within configured time limits.")
            .RequireAuthorization(SecurityPolicies.InventoryRead)
            .Produces<InventoryReportResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ProducesProblem(StatusCodes.Status504GatewayTimeout);

        return routes;
    }

    private static async Task<IResult> GetCategoriesAsync(
            IInventoryReportService reports,
            string? category = null,
            decimal? minValue = null,
            bool includeZero = false,
            string? sortBy = null,
            CancellationToken cancellationToken = default)
    {
        var errors = ValidateQuery(minValue, sortBy);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        try
        {
            sortBy ??= "Category";
            var query = new ReportQuery(category, minValue, includeZero, Enum.Parse<QuerySortField>(sortBy, true));
            var report = await reports.GetReportAsync(query, cancellationToken);
            return TypedResults.Ok(InventoryReportMapper.ToResponse(report));
        }
        catch (InventoryDataException ex)
        {
            return ToProblem(ex);
        }
    }

    // Deliberately generic: upstream details (hostnames, status codes, ids) stay in the logs, not in the response.
    private static ProblemHttpResult ToProblem(InventoryDataException ex)
    {
        var (status, title, code) = ex.Failure switch
        {
            InventoryDataFailure.Timeout => (StatusCodes.Status504GatewayTimeout, "The inventory service timed out.", "upstream_timeout"),
            InventoryDataFailure.Unavailable => (StatusCodes.Status503ServiceUnavailable, "The inventory service is unavailable.", "upstream_unavailable"),
            _ => (StatusCodes.Status502BadGateway, "The inventory service returned data that could not be used.", "upstream_invalid_data"),
        };

        return TypedResults.Problem(
            statusCode: status,
            title: title,
            detail: "A complete and consistent inventory dataset could not be retrieved. Please try again later.",
            extensions: new Dictionary<string, object?> { ["code"] = code });
    }

    private static Dictionary<string, string[]> ValidateQuery(decimal? minValue, string? sortBy)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (minValue is < 0)
        {
            errors["minValue"] = ["minValue must be greater than or equal to 0."];
        }

        if (sortBy is not null && !ValidSortNames.Contains(sortBy, StringComparer.InvariantCultureIgnoreCase))
        {
            errors["sortBy"] = [$"sortBy must be one of: {string.Join(", ", ValidSortNames)}."];
        }

        return errors;
    }
}
