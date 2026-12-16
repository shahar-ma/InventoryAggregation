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
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace InventoryAggregation.Tests.Endpoints;

/// <summary>
/// Hosts the real application (real pipeline, DI, validation, aggregation, caching) and replaces only the outermost
/// dependency - the record source - with a delegate, so tests control what "upstream" produced.
/// </summary>
public class ApiFactory : WebApplicationFactory<ApiMarker>
{
    public const string TestScheme = "Test";
    public const string TestAuthHeader = "X-Test-Auth";
    public const string TestScopeHeader = "X-Test-Scope";
    public const string TestScopeClaimTypeHeader = "X-Test-Scope-Type";

    /// <summary>What the stand-in record source does. Tests replace this per scenario (tests in one class run sequentially).</summary>
    public Func<Task<RetrievedInventory>> Behavior { get; set; } = () => Task.FromResult(new RetrievedInventory([], 0));

    protected virtual string ApiKey => "test-api-key";

    protected virtual string Authority => "https://auth.test/";

    protected virtual bool EnableTestAuth => true;

    /// <summary>Creates an HTTP client authenticated with the default <c>inventory.read</c> scope.</summary>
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

    protected override void ConfigureWebHost(IWebHostBuilder builder)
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
