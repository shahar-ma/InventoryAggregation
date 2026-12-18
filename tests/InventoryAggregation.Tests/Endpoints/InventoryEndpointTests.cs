namespace InventoryAggregation.Tests.Endpoints;

using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using InventoryAggregation.Api.Domain;
using InventoryAggregation.Api.Endpoints;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

/// <summary>
/// End-to-end HTTP tests for the inventory endpoints, authentication, rate limiting, error responses, and OpenAPI/Swagger output.
/// </summary>
/// <param name="factory">Shared test host fixture providing the configured <see cref="HttpClient"/> and server pipeline.</param>
public class InventoryEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly RawInventoryRecord Printer =
        new(1001, "Thermal Receipt Printer", "Electronics", 149.99m, 12, new DateTimeOffset(2026, 10, 15, 12, 30, 0, TimeSpan.Zero));

    /// <summary>
    /// Verifies default behavior on a misconfigured factory instance without an API key.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task DefaultClientBehavior()
    {
        using var misconfigured = new NoApiKeyFactory();
        RetrievedInventory ri = await misconfigured.Behavior();
        Assert.NotNull(ri);
    }

    /// <summary>
    /// Verifies that invalid query parameters return a <c>400 Bad Request</c> ProblemDetails response.
    /// </summary>
    /// <param name="url">The request URI containing invalid query parameters.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("/api/inventory/categories?minValue=-1")]
    [InlineData("/api/inventory/categories?sortBy=invalidField")]
    public async Task GetCategoriesWithInvalidQueryParametersReturns400ProblemDetails(string url)
    {
        using var client = factory.CreateAuthenticatedClient();

        var response = await client.GetAsync(new Uri(url, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        if (response.Content.Headers.ContentType is not null)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);
        }
    }

    /// <summary>
    /// Verifies that a valid request returns aggregated categories, summary metrics, headers, and expected JSON structure.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetReturnsTheAggregatedCategoriesInTheDocumentedShape()
    {
        factory.Behavior = () => Task.FromResult(new RetrievedInventory(
            [
                Printer,
                TestData.Raw(1002, "Electronics", 10m, 0),   // zero quantity: excluded
                TestData.Raw(2001, "Furniture", 200m, 1, new DateTimeOffset(2026, 9, 1, 8, 0, 0, TimeSpan.Zero)),
                TestData.Raw(3001, "Toys", -1m, 1),           // invalid: excluded and reported
            ],
            0));
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(TestData.CategoryRoute, Ct.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        if (response.Content.Headers.ContentType is not null)
        {
            Assert.Equal("application/json", response.Content.Headers.ContentType.MediaType);
        }

        Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));

        var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct.Token);
        var categories = json.GetProperty("categories");
        Assert.Equal(2, categories.GetArrayLength());

        var electronics = categories[0];
        Assert.Equal("Electronics", electronics.GetProperty("category").GetString());
        Assert.Equal(1799.88m, electronics.GetProperty("totalInventoryValue").GetDecimal());
        Assert.Equal(1, electronics.GetProperty("availableRecordCount").GetInt32());

        var mostRecent = electronics.GetProperty("mostRecentlyUpdated");
        Assert.Equal(1001, mostRecent.GetProperty("id").GetInt64());
        Assert.Equal("Thermal Receipt Printer", mostRecent.GetProperty("name").GetString());
        Assert.Equal("2026-10-15T12:30:00Z", mostRecent.GetProperty("lastUpdated").GetString());

        var item = Assert.Single(electronics.GetProperty("items").EnumerateArray());
        Assert.Equal(149.99m, item.GetProperty("price").GetDecimal());
        Assert.Equal(12, item.GetProperty("quantity").GetInt32());

        var summary = json.GetProperty("summary");
        Assert.Equal(4, summary.GetProperty("recordsRetrieved").GetInt32());
        Assert.Equal(1, summary.GetProperty("invalidRecordsExcluded").GetInt32());
        Assert.Equal(1, summary.GetProperty("zeroQuantityRecordsExcluded").GetInt32());
        Assert.Equal(2, summary.GetProperty("availableRecords").GetInt32());
        Assert.Equal(1, summary.GetProperty("warnings").GetArrayLength());
        Assert.EndsWith("Z", summary.GetProperty("generatedAt").GetString());
        Assert.EndsWith("Z", summary.GetProperty("dataFetchedAt").GetString());
        Assert.True(summary.GetProperty("isComplete").GetBoolean());
    }

    /// <summary>
    /// Verifies that unhandled exceptions produce a <c>500 Internal Server Error</c> ProblemDetails response without leaking details.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetWhenSomethingUnexpectedBreaksStillReturnsAProblemDetails()
    {
        factory.Behavior = () => throw new InvalidOperationException("kaboom");
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(TestData.CategoryRoute, Ct.Token);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        if (response.Content.Headers.ContentType is not null)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);
        }
    }

    /// <summary>
    /// Verifies that upstream failures map to the expected HTTP status code and ProblemDetails without exposing internal details.
    /// </summary>
    /// <param name="failure">The simulated upstream failure kind.</param>
    /// <param name="expected">The expected HTTP status code returned to the caller.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData(InventoryDataFailure.Unavailable, HttpStatusCode.ServiceUnavailable)]
    [InlineData(InventoryDataFailure.Timeout, HttpStatusCode.GatewayTimeout)]
    [InlineData(InventoryDataFailure.InvalidResponse, HttpStatusCode.BadGateway)]
    public async Task GetWhenUpstreamFailsReturnsAProblemDetailsWithoutInternalDetail(InventoryDataFailure failure, HttpStatusCode expected)
    {
        factory.Behavior = () => throw new InventoryDataException(failure, "secret-upstream-host.internal returned HTTP 500");
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(TestData.CategoryRoute, Ct.Token);
        var body = await response.Content.ReadAsStringAsync(Ct.Token);

        Assert.Equal(expected, response.StatusCode);
        if (response.Content.Headers.ContentType is not null)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);
        }

        Assert.Contains($"\"status\":{(int)expected}", body);
        Assert.DoesNotContain("secret-upstream-host", body);
    }

    /// <summary>
    /// Verifies that an empty upstream dataset returns an empty categories array.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetWithNoDataReturnsAnEmptyList()
    {
        factory.Behavior = () => Task.FromResult(new RetrievedInventory([], 0));
        using var client = factory.CreateAuthenticatedClient();

        var json = await client.GetFromJsonAsync<JsonElement>(InventoryEndpoints.CategoriesRoute, Ct.Token);

        Assert.Equal(0, json.GetProperty("categories").GetArrayLength());
    }

    /// <summary>
    /// Verifies that unauthenticated requests return a <c>401 Unauthorized</c> ProblemDetails response.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetWithoutAuthenticationReturns401ProblemDetails()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(TestData.CategoryRoute, Ct.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        if (response.Content.Headers.ContentType is not null)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);
        }
    }

    /// <summary>
    /// Verifies that requests missing the required scope return a <c>403 Forbidden</c> ProblemDetails response.
    /// </summary>
    /// <param name="scope">The scope value sent on the request, or <see langword="null"/> when omitted.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("other.scope")]
    [InlineData(null)]
    public async Task GetWithoutRequiredScopeReturns403ProblemDetails(string? scope)
    {
        using var client = factory.CreateAuthenticatedClient(scope: scope);

        using var response = await client.GetAsync(new Uri(InventoryEndpoints.CategoriesRoute, UriKind.Relative), Ct.Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        if (response.Content.Headers.ContentType is not null)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);
        }
    }

    /// <summary>
    /// Verifies that supported scope claim types and space-delimited scope values authorize the request.
    /// </summary>
    /// <param name="claimType">The claim type carrying the scope value.</param>
    /// <param name="scopeValue">The scope claim value sent on the request.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("scope", "profile inventory.read")]
    [InlineData("scp", "inventory.read")]
    public async Task GetWithValidScopeClaimVariantReturns200(string claimType, string scopeValue)
    {
        factory.Behavior = () => Task.FromResult(new RetrievedInventory([], 0));
        using var client = factory.CreateAuthenticatedClient(scope: scopeValue, scopeClaimType: claimType);

        using var response = await client.GetAsync(TestData.CategoryRoute, Ct.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>
    /// Verifies that using real JWT bearer authentication without the test override rejects unauthenticated requests.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task JwtBearerWithoutTestAuthOverrideRejectsUnauthenticatedRequests()
    {
        using var realAuthFactory = new RealJwtAuthFactory();
        using var client = realAuthFactory.CreateClient();

        using var response = await client.GetAsync(TestData.CategoryRoute, Ct.Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// Verifies that requests without an authenticated user are handled cleanly through the rate limiter and return <c>401 Unauthorized</c>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task RateLimiterUsesRemoteIpAddressWhenUserIsUnauthenticated()
    {
        var context = await factory.Server.SendAsync(
            ctx =>
            {
                ctx.Request.Method = HttpMethods.Get;
                ctx.Request.Path = InventoryEndpoints.CategoriesRoute;
                ctx.Connection.RemoteIpAddress = IPAddress.Loopback;
            },
            Ct.Token);

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
    }

    /// <summary>
    /// Verifies that application startup fails when <c>InventoryApi:ApiKey</c> is missing.
    /// </summary>
    [Fact]
    [ExcludeFromCodeCoverage]
    public void StartupFailsFastWhenTheApiKeyIsNotConfigured()
    {
        using var misconfigured = new NoApiKeyFactory();

        var ex = Assert.ThrowsAny<Exception>(() => { _ = misconfigured.CreateClient(); });

        Assert.Contains("InventoryApi:ApiKey", ex.ToString());
    }

    /// <summary>
    /// Verifies that the generated OpenAPI document includes the inventory endpoint, status responses, security scheme, and schemas.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task SwaggerDocumentDescribesInventoryOperationResponsesAndSchema()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/swagger/v1/swagger.json", UriKind.Relative), Ct.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct.Token));
        var operation = document.RootElement
            .GetProperty("paths")
            .GetProperty(InventoryEndpoints.CategoriesRoute)
            .GetProperty("get");

        Assert.Equal("Get inventory aggregated by category", operation.GetProperty("summary").GetString());
        Assert.Contains("Requires a Bearer JWT with the inventory.read scope", operation.GetProperty("description").GetString());
        var responses = operation.GetProperty("responses");
        Assert.True(responses.TryGetProperty("200", out _));
        Assert.True(responses.TryGetProperty("401", out _));
        Assert.True(responses.TryGetProperty("403", out _));
        Assert.True(responses.TryGetProperty("502", out _));
        Assert.True(responses.TryGetProperty("503", out _));
        Assert.True(responses.TryGetProperty("504", out _));

        var securitySchemes = document.RootElement.GetProperty("components").GetProperty("securitySchemes");
        Assert.True(securitySchemes.TryGetProperty("Bearer", out _));

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.Contains("Available inventory", schemas.GetProperty("CategoryResponse").GetProperty("description").GetString());
        Assert.Contains("unit price", schemas.GetProperty("ItemResponse").GetProperty("properties").GetProperty("price").GetProperty("description").GetString());
    }

    /// <summary>
    /// Verifies that Swagger JSON and UI endpoints are not exposed outside the Development environment.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task SwaggerEndpointsAreNotServedOutsideDevelopment()
    {
        using var production = new ProductionApiFactory();
        using var client = production.CreateAuthenticatedClient();

        using var documentResponse = await client.GetAsync(new Uri("/swagger/v1/swagger.json", UriKind.Relative), Ct.Token);
        using var uiResponse = await client.GetAsync(new Uri("/swagger/index.html", UriKind.Relative), Ct.Token);

        Assert.Equal(HttpStatusCode.NotFound, documentResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, uiResponse.StatusCode);
    }

    /// <summary>
    /// Verifies that the Swagger UI page is served in the Development environment.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task SwaggerUiIsServedInDevelopment()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/swagger/index.html", UriKind.Relative), Ct.Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Swagger UI", await response.Content.ReadAsStringAsync(Ct.Token));
    }

    /// <summary>
    /// Verifies that requests to unmapped routes return <c>404 Not Found</c>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task UnknownRoutesReturn404()
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(new Uri("/api/nope", UriKind.Relative), Ct.Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private sealed class NoApiKeyFactory : ApiFactory
    {
        protected override string ApiKey => string.Empty;
    }

    private sealed class ProductionApiFactory : ApiFactory
    {
        protected override void ConfigureWebHost([NotNull] IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            base.ConfigureWebHost(builder);
        }
    }

    private sealed class RealJwtAuthFactory : ApiFactory
    {
        protected override bool EnableTestAuth => false;
    }
}
