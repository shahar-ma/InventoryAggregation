namespace InventoryAggregation.Tests.Inventory;

using System.Net;
using InventoryAggregation.Api.Infrastructure;
using InventoryAggregation.Api.Inventory;
using InventoryAggregation.Tests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The real HTTP pipeline - typed client, IHttpClientFactory, standard resilience handler - driven against a scripted
/// primary handler. Timings are shrunk to milliseconds through configuration; the behaviour under test is the production wiring.
/// </summary>
public class InventoryApiResilienceTests
{
    /// <summary>
    /// Verifies that a request exceeding the configured attempt timeout is cut off and retried.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task AHungAttemptIsCutOffByTheAttemptTimeoutAndRetried()
    {
        using var harness = new Harness(
            StubHttpHandler.Script(Steps.Hang(), Steps.Ok()),
            Resilience("AttemptTimeout", "00:00:00.200"));

        await harness.Client.GetPageAsync(1, 25, Ct.Token);

        Assert.Equal(2, harness.Handler.CallCount);
    }

    /// <summary>
    /// Verifies that an unresponsive upstream that still times out after retries fails with <see cref="InventoryDataFailure.Timeout"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task AnUpstreamThatNeverAnswersBecomesATimeoutFailure()
    {
        using var harness = new Harness(
            StubHttpHandler.Script(Steps.Hang()),
            new Dictionary<string, string?>
            {
                ["InventoryApi:Resilience:AttemptTimeout"] = "00:00:00.200",
                ["InventoryApi:Resilience:MaxRetryAttempts"] = "1",
            });
        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => harness.Client.GetPageAsync(1, 25, Ct.Token));

        Assert.Equal(InventoryDataFailure.Timeout, ex.Failure);
        Assert.Equal(2, harness.Handler.CallCount);
    }

    /// <summary>
    /// Verifies that <see cref="IInventoryPageClient"/> resolves from DI with production handler wiring when no test override is applied.
    /// </summary>
    [Fact]
    public void BuildsTheClientWithTheProductionPrimaryHandlerWhenNothingOverridesIt()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["InventoryApi:BaseUrl"] = "https://inventory.test/",
                ["InventoryApi:ApiKey"] = "unit-test-key",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMetrics();
        services.AddInventoryApiClient(configuration);
        using var provider = services.BuildServiceProvider(validateScopes: true);

        var client = provider.GetRequiredService<IInventoryPageClient>();   // no network call is made

        Assert.NotNull(client);
    }

    /// <summary>
    /// Verifies that client error status codes are not retried and map to <see cref="InventoryDataFailure.InvalidResponse"/>.
    /// </summary>
    /// <param name="status">The HTTP status code returned by the simulated upstream.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task DoesNotRetryClientErrors(HttpStatusCode status)
    {
        using var harness = new Harness(StubHttpHandler.Script(Steps.Status(status)));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => harness.Client.GetPageAsync(1, 25, Ct.Token));

        Assert.Equal(InventoryDataFailure.InvalidResponse, ex.Failure);
        Assert.Equal(1, harness.Handler.CallCount);
    }

    /// <summary>
    /// Verifies that omitting the resilience configuration section falls back to default resilience settings.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task FallsBackToDefaultResilienceSettingsWhenTheSectionIsAbsent()
    {
        using var harness = new Harness(StubHttpHandler.Script(Steps.Ok()), includeResilienceSection: false);

        var page = await harness.Client.GetPageAsync(1, 25, Ct.Token);

        Assert.Equal(1, page.TotalRecords);
    }

    /// <summary>
    /// Verifies that exhausting configured retries on server errors throws <see cref="InventoryDataFailure.Unavailable"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task GivesUpAfterTheConfiguredRetriesWithAnUnavailableFailure()
    {
        using var harness = new Harness(StubHttpHandler.Script(Steps.Status(HttpStatusCode.InternalServerError)));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => harness.Client.GetPageAsync(1, 25, Ct.Token));

        Assert.Equal(InventoryDataFailure.Unavailable, ex.Failure);
        Assert.Equal(3, harness.Handler.CallCount);
    }

    /// <summary>
    /// Verifies that a base URL containing a path prefix is preserved when building page request URIs.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task KeepsAPathPrefixInTheBaseAddress()
    {
        using var harness = new Harness(
            StubHttpHandler.Script(Steps.Ok()),
            new Dictionary<string, string?> { ["InventoryApi:BaseUrl"] = "https://inventory.test/v1" });

        await harness.Client.GetPageAsync(1, 25, Ct.Token);

        Assert.Equal("https://inventory.test/v1/api/records?page=1&pageSize=25", harness.Handler.Requests.Single().Uri.ToString());
    }

    /// <summary>
    /// Verifies that repeated transport exceptions across all attempts fail with <see cref="InventoryDataFailure.Unavailable"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task PersistentTransportErrorsBecomeUnavailable()
    {
        using var harness = new Harness(StubHttpHandler.Script(Steps.Throw(new HttpRequestException("down"))));

        var ex = await Assert.ThrowsAsync<InventoryDataException>(() => harness.Client.GetPageAsync(1, 25, Ct.Token));

        Assert.Equal(InventoryDataFailure.Unavailable, ex.Failure);
        Assert.Equal(3, harness.Handler.CallCount);
    }

    /// <summary>
    /// Verifies that transient status codes are retried until a subsequent page response succeeds.
    /// </summary>
    /// <param name="transient">The transient HTTP status code simulated before recovery.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    public async Task RetriesTransientStatusCodesUntilTheUpstreamRecovers(HttpStatusCode transient)
    {
        using var harness = new Harness(StubHttpHandler.Script(Steps.Status(transient), Steps.Status(transient), Steps.Ok()));

        var page = await harness.Client.GetPageAsync(1, 25, Ct.Token);

        Assert.Equal(1, page.TotalRecords);
        Assert.Equal(3, harness.Handler.CallCount);   // 1 attempt + 2 retries
    }

    /// <summary>
    /// Verifies that a transient transport failure is retried and succeeds when a later attempt completes.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task RetriesTransportErrors()
    {
        using var harness = new Harness(StubHttpHandler.Script(Steps.Throw(new HttpRequestException("reset by peer")), Steps.Ok()));

        await harness.Client.GetPageAsync(1, 25, Ct.Token);

        Assert.Equal(2, harness.Handler.CallCount);
    }

    /// <summary>
    /// Verifies that requests include the configured API key header, JSON accept header, and expected query parameters.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task SendsTheApiKeyAndAcceptHeadersToTheConfiguredBaseAddress()
    {
        using var harness = new Harness(StubHttpHandler.Script(Steps.Ok()));

        await harness.Client.GetPageAsync(3, 25, Ct.Token);

        var request = Assert.Single(harness.Handler.Requests);
        Assert.Equal("https://inventory.test/api/records?page=3&pageSize=25", request.Uri.ToString());
        Assert.Equal("unit-test-key", request.Headers["X-Api-Key"]);
        Assert.Contains("application/json", request.Headers["Accept"]);
    }

    /// <summary>
    /// Verifies that consecutive failures open the circuit breaker so subsequent calls fail fast without hitting upstream.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    public async Task TheCircuitOpensAfterRepeatedFailuresAndFailsFastWithoutCallingUpstream()
    {
        using var harness = new Harness(
            StubHttpHandler.Script(Steps.Status(HttpStatusCode.InternalServerError)),
            new Dictionary<string, string?>
            {
                ["InventoryApi:Resilience:MaxRetryAttempts"] = "1",
                ["InventoryApi:Resilience:BreakerMinimumThroughput"] = "2",
            });

        var first = await Assert.ThrowsAsync<InventoryDataException>(() => harness.Client.GetPageAsync(1, 25, Ct.Token));
        var callsAfterFirst = harness.Handler.CallCount;
        var second = await Assert.ThrowsAsync<InventoryDataException>(() => harness.Client.GetPageAsync(1, 25, Ct.Token));

        Assert.Equal(2, callsAfterFirst);                       // 1 attempt + 1 retry, both failures
        Assert.Equal(InventoryDataFailure.Unavailable, first.Failure);
        Assert.Equal(InventoryDataFailure.Unavailable, second.Failure);
        Assert.Equal(callsAfterFirst, harness.Handler.CallCount);   // circuit is open: no further upstream call
    }

    private static Dictionary<string, string?> Resilience(string key, string value) => new() { [$"InventoryApi:Resilience:{key}"] = value };

    private sealed class Harness : IDisposable
    {
        private readonly ServiceProvider provider;

        /// <summary>Initializes a new instance of the <see cref="Harness"/> class.</summary>
        /// <param name="responder">
        /// Callback invoked for each outgoing request, receiving the <see cref="HttpRequestMessage"/>, the 1-based call
        /// number, and the request <see cref="CancellationToken"/>.
        /// </param>
        /// <param name="overrides">
        /// Optional configuration key-value overrides applied on top of the default test settings.
        /// </param>
        /// <param name="includeResilienceSection">
        /// Indicates whether default fast-timeout resilience settings are pre-populated before applying <paramref name="overrides"/>.
        /// </param>
        /// <remarks>Test harness hosting the inventory HTTP client and resilience pipeline backed by a scripted handler.</remarks>
        public Harness(
            Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder,
            IDictionary<string, string?>? overrides = null,
            bool includeResilienceSection = true)
        {
            var settings = new Dictionary<string, string?>
            {
                ["InventoryApi:BaseUrl"] = "https://inventory.test/",
                ["InventoryApi:ApiKey"] = "unit-test-key",
            };

            if (includeResilienceSection)
            {
                settings["InventoryApi:Resilience:MaxRetryAttempts"] = "2";
                settings["InventoryApi:Resilience:RetryDelay"] = "00:00:00.001";
                settings["InventoryApi:Resilience:UseJitter"] = "false";
                settings["InventoryApi:Resilience:AttemptTimeout"] = "00:00:01";
                settings["InventoryApi:Resilience:TotalTimeout"] = "00:00:30";
                settings["InventoryApi:Resilience:BreakerFailureRatio"] = "0.5";
                settings["InventoryApi:Resilience:BreakerMinimumThroughput"] = "100"; // effectively off unless a test lowers it
                settings["InventoryApi:Resilience:BreakerSamplingDuration"] = "00:00:30";
                settings["InventoryApi:Resilience:BreakerBreakDuration"] = "00:00:30";
            }

            foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
            {
                settings[key] = value;
            }

            var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            Handler = new StubHttpHandler(responder);

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMetrics();
            services.AddInventoryApiClient(configuration).ConfigurePrimaryHttpMessageHandler(() => Handler);
            provider = services.BuildServiceProvider(validateScopes: true);
        }

        /// <summary>
        /// Gets the resolved <see cref="IInventoryPageClient"/> backed by the test service provider.
        /// </summary>
        public IInventoryPageClient Client => provider.GetRequiredService<IInventoryPageClient>();

        /// <summary>
        /// Gets the scriptable HTTP handler used to intercept outbound requests during the test.
        /// </summary>
        public StubHttpHandler Handler { get; }

        /// <summary>
        /// Disposes the underlying <see cref="ServiceProvider"/> and its registered resources.
        /// </summary>
        public void Dispose() => provider.Dispose();
    }
}
