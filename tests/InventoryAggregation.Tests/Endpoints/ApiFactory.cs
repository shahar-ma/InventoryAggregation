namespace InventoryAggregation.Tests.Endpoints;

using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text.Encodings.Web;
using InventoryAggregation.Api;
using InventoryAggregation.Api.Inventory;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Hosts the real application (real pipeline, DI, validation, aggregation, caching) and replaces only the outermost
/// dependency - the record source - with a delegate, so tests control what "upstream" produced.
/// </summary>
public class ApiFactory : WebApplicationFactory<ApiMarker>
{
    /// <summary>Request header name used to supply the authenticated test subject.</summary>
    public const string TestAuthHeader = "X-Test-Auth";

    /// <summary>Authentication scheme name registered for test requests.</summary>
    public const string TestScheme = "Test";

    /// <summary>Request header name used to override the scope claim type in test authentication.</summary>
    public const string TestScopeClaimTypeHeader = "X-Test-Scope-Type";

    /// <summary>Request header name used to supply test scope claim values.</summary>
    public const string TestScopeHeader = "X-Test-Scope";

    /// <summary>Gets or Sets what the stand-in record source does. Tests replace this per scenario (tests in one class run sequentially).</summary>
    public Func<Task<RetrievedInventory>> Behavior { get; set; } = () => Task.FromResult(new RetrievedInventory([], 0));

    /// <summary>
    /// Gets the Api Key.
    /// </summary>
    protected virtual string ApiKey => "test-api-key";

    /// <summary>
    /// Gets the Authority.
    /// </summary>
    protected virtual string Authority => "https://auth.test/";

    /// <summary>
    /// Gets a value indicating whether EnableTestAuth flag is on.
    /// </summary>
    protected virtual bool EnableTestAuth => true;

    /// <summary>
    /// Creates an HTTP client authenticated with the default <c>inventory.read</c> scope.
    /// </summary>
    /// <param name="scope">The scope value to attach to the test request, or <see langword="null"/> to omit the scope header.</param>
    /// <param name="scopeClaimType">The claim type used when emitting the scope claim.</param>
    /// <returns>A configured <see cref="HttpClient"/> sending test authentication headers.</returns>
    public HttpClient CreateAuthenticatedClient(string? scope = "inventory.read", string scopeClaimType = "scope")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHeader, "test-user");
        if (scope is not null)
        {
            client.DefaultRequestHeaders.Add(TestScopeHeader, scope);
            if (scopeClaimType != "scope")
            {
                client.DefaultRequestHeaders.Add(TestScopeClaimTypeHeader, scopeClaimType);
            }
        }

        return client;
    }

    /// <summary>
    /// Configures the web host with test configuration overrides, a delegating inventory record source, and test authentication.
    /// </summary>
    /// <param name="builder">The <see cref="IWebHostBuilder"/> used to customize application configuration and test services.</param>
    protected override void ConfigureWebHost([NotNull] IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["InventoryApi:BaseUrl"] = "https://inventory.test/",
            ["InventoryApi:ApiKey"] = ApiKey,
            ["InventoryApi:CacheDuration"] = "00:00:00",   // no caching between scenarios
            ["InventoryApi:MaxStale"] = "00:00:00",        // validation requires MaxStale = 0 when caching is off (appsettings.json sets 15 min)
            ["InventoryApi:FailureRetryDelay"] = "00:00:00", // the cache is a singleton shared by every scenario: no failure cooldown carrying over
            ["Authentication:Authority"] = Authority,
            ["Authentication:Audience"] = "inventory-aggregation-api",
            ["Authentication:RequiredScope"] = "inventory.read",
        }));

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IInventoryRecordSource>(new DelegatingSource(() => Behavior()));
            if (EnableTestAuth)
            {
                services.AddAuthentication(TestScheme)
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestScheme, _ => { });
            }
        });
    }

    private sealed class DelegatingSource(Func<Task<RetrievedInventory>> behavior) : IInventoryRecordSource
    {
        /// <summary>
        /// Invokes the configured test behavior delegate to return a simulated retrieved inventory result.
        /// </summary>
        /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
        /// <returns>A task representing the asynchronous operation that yields the <see cref="RetrievedInventory"/> result.</returns>
        public Task<RetrievedInventory> GetAllAsync(CancellationToken cancellationToken) => behavior();
    }

    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(TestAuthHeader, out var subject) || string.IsNullOrEmpty(subject))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new List<Claim> { new("sub", subject.ToString()) };
            if (Request.Headers.TryGetValue(TestScopeHeader, out var scope) && !string.IsNullOrEmpty(scope))
            {
                var claimType = Request.Headers.TryGetValue(TestScopeClaimTypeHeader, out var type) && !string.IsNullOrEmpty(type)
                    ? type.ToString()
                    : "scope";
                claims.Add(new Claim(claimType, scope.ToString()));
            }

            var identity = new ClaimsIdentity(claims, TestScheme);
            var principal = new ClaimsPrincipal(identity);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, TestScheme)));
        }
    }
}
