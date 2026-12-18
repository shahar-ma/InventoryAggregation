namespace InventoryAggregation.Tests.Inventory;

using System.Net;
using System.Text;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Polly.CircuitBreaker;
using Polly.Timeout;

/// <summary>The client in isolation (no resilience pipeline): how each kind of upstream outcome is translated.</summary>
public class InventoryPageClientTests
{
    /// <summary>
    /// Verifies that cancellation signaled by the caller's <see cref="CancellationToken"/> is not swallowed or remapped.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetPageAsyncCallerCancellationIsNotSwallowed()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var (client, _) = Create(StubHttpHandler.Script(Steps.Ok()));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GetAsync(client, cts.Token));
    }

    /// <summary>
    /// Verifies that a <see cref="TaskCanceledException"/> not caused by the caller token is treated as <see cref="InventoryDataFailure.Timeout"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetPageAsyncCancellationThatIsNotTheCallersBecomesTimeout()
    {
        var (client, _) = Create((_, _, _) => throw new TaskCanceledException("handler timeout"));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => GetAsync(client, Ct.Token));

        Assert.Equal(InventoryDataFailure.Timeout, ex.Failure);
    }

    /// <summary>
    /// Verifies that non-success HTTP status codes map to the expected <see cref="InventoryDataFailure"/> category and message.
    /// </summary>
    /// <param name="status">The HTTP status code returned by the handler.</param>
    /// <param name="expected">The expected <see cref="InventoryDataFailure"/> value.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, InventoryDataFailure.Unavailable)]
    [InlineData(HttpStatusCode.ServiceUnavailable, InventoryDataFailure.Unavailable)]
    [InlineData(HttpStatusCode.RequestTimeout, InventoryDataFailure.Unavailable)]
    [InlineData(HttpStatusCode.TooManyRequests, InventoryDataFailure.Unavailable)]
    [InlineData(HttpStatusCode.BadRequest, InventoryDataFailure.InvalidResponse)]
    [InlineData(HttpStatusCode.Unauthorized, InventoryDataFailure.InvalidResponse)]
    [InlineData(HttpStatusCode.NotFound, InventoryDataFailure.InvalidResponse)]
    [InlineData(HttpStatusCode.Found, InventoryDataFailure.InvalidResponse)]
    public async Task GetPageAsyncMapsNonSuccessStatusCodes(HttpStatusCode status, InventoryDataFailure expected)
    {
        var (client, _) = Create((_, _, _) => Task.FromResult(new HttpResponseMessage(status)));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => GetAsync(client, Ct.Token));

        Assert.Equal(expected, ex.Failure);
        Assert.Contains(((int)status).ToString(), ex.Message);
    }

    /// <summary>
    /// Verifies that other resilience pipeline rejections such as <see cref="BrokenCircuitException"/> map to <see cref="InventoryDataFailure.Unavailable"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetPageAsyncOtherPipelineRejectionsBecomeUnavailable()
    {
        var (client, _) = Create((_, _, _) => throw new BrokenCircuitException("open"));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => GetAsync(client, Ct.Token));

        Assert.Equal(InventoryDataFailure.Unavailable, ex.Failure);
    }

    /// <summary>
    /// Verifies that valid JSON responses parse pagination metadata and records while preserving missing nullable fields.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetPageAsyncParsesTheEnvelopeAndRecordsAndBuildsTheRequestUri()
    {
        var body = TestData.PageJson(
            2,
            25,
            3,
            52,
            TestData.RecordJson(1001),
            new { id = 1002, name = (string?)null, category = "Electronics", price = 1.5m, quantity = 2, lastUpdated = "2026-10-15T12:30:00Z" });
        var (client, handler) = Create((_, _, _) => Task.FromResult(StubHttpHandler.Json(body)));

        var page = await client.GetPageAsync(2, 25, Ct.Token);

        Assert.Equal("https://inventory.test/api/records?page=2&pageSize=25", handler.Requests.Single().Uri.ToString());
        Assert.Equal((2, 25, 3, 52, 2), (page.Page, page.PageSize, page.TotalPages, page.TotalRecords, page.Records.Count));
        var first = page.Records[0]!;
        Assert.Equal((1001L, "Item 1001", "Electronics", 149.99m, 12), (first.Id!.Value, first.Name, first.Category, first.Price!.Value, first.Quantity!.Value));
        Assert.Equal(TestData.T0, first.LastUpdated);
        Assert.Null(page.Records[1]!.Name);   // a missing field stays visible instead of becoming a default
    }

    /// <summary>
    /// Verifies that <see cref="TimeoutRejectedException"/> from a timeout policy maps to <see cref="InventoryDataFailure.Timeout"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetPageAsyncPipelineTimeoutsBecomeTimeout()
    {
        var (client, _) = Create((_, _, _) => throw new TimeoutRejectedException("timed out"));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => GetAsync(client, Ct.Token));

        Assert.Equal(InventoryDataFailure.Timeout, ex.Failure);
    }

    /// <summary>
    /// Verifies that malformed or type-mismatched JSON payloads are rejected with <see cref="InventoryDataFailure.InvalidResponse"/>.
    /// </summary>
    /// <param name="body">The malformed response payload under test.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("{not json")]
    [InlineData("")]
    [InlineData("[1,2,3]")]
    [InlineData("""{"records":[],"page":"one","pageSize":25,"totalPages":1,"totalRecords":0}""")]
    public async Task GetPageAsyncRejectsAMalformedBody(string body)
    {
        await GetPageAsyncRejectsAsync(body);
    }

    /// <summary>
    /// Verifies that JSON payloads missing required envelope properties are rejected with <see cref="InventoryDataFailure.InvalidResponse"/>.
    /// </summary>
    /// <param name="body">The JSON response body missing required envelope fields.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("null")]
    [InlineData("""{"records":[],"pageSize":25,"totalPages":1,"totalRecords":0}""")]
    [InlineData("""{"records":[],"page":1,"totalPages":1,"totalRecords":0}""")]
    [InlineData("""{"records":[],"page":1,"pageSize":25,"totalRecords":0}""")]
    [InlineData("""{"records":[],"page":1,"pageSize":25,"totalPages":1}""")]
    [InlineData("""{"page":1,"pageSize":25,"totalPages":1,"totalRecords":0}""")]
    public async Task GetPageAsyncRejectsAnIncompleteEnvelope(string body)
    {
        await GetPageAsyncRejectsAsync(body);
    }

    /// <summary>
    /// Verifies that responses with a non-JSON content type are rejected with <see cref="InventoryDataFailure.InvalidResponse"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetPageAsyncRejectsANonJsonContentType()
    {
        var (client, _) = Create((_, _, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html/>", Encoding.UTF8, "text/html") }));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => GetAsync(client, Ct.Token));

        Assert.Equal(InventoryDataFailure.InvalidResponse, ex.Failure);
    }

    /// <summary>
    /// Verifies that <see cref="HttpRequestException"/> transport failures become <see cref="InventoryDataFailure.Unavailable"/> and preserve the inner exception.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GetPageAsyncTransportErrorsBecomeUnavailable()
    {
        var inner = new HttpRequestException("connection refused");
        var (client, _) = Create((_, _, _) => throw inner);

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => GetAsync(client, Ct.Token));

        Assert.Equal(InventoryDataFailure.Unavailable, ex.Failure);
        Assert.Same(inner, ex.InnerException);
    }

    private static (InventoryPageClient Client, StubHttpHandler Handler) Create(
                                                Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        var handler = new StubHttpHandler(responder);
#pragma warning disable CA2000 // Dispose objects before losing scope
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://inventory.test/") };
#pragma warning restore CA2000 // Dispose objects before losing scope
        return (new InventoryPageClient(http, NullLogger<InventoryPageClient>.Instance), handler);
    }

    private static Task<InventoryPage> GetAsync(InventoryPageClient client, CancellationToken token = default) =>
        client.GetPageAsync(1, 25, token);

    private static async Task GetPageAsyncRejectsAsync(string body)
    {
        var (client, _) = Create((_, _, _) => Task.FromResult(StubHttpHandler.Json(body)));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => GetAsync(client, Ct.Token)).ConfigureAwait(false);

        Assert.Equal(InventoryDataFailure.InvalidResponse, ex.Failure);
    }
}
