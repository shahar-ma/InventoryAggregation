using InventoryAggregation.Api.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Threading.RateLimiting;

namespace InventoryAggregation.Api.Infrastructure;

/// <summary>Authorization policy names used by the API.</summary>
public static class SecurityPolicies
{
    /// <summary>Policy required to read aggregated inventory reports.</summary>
    public const string InventoryRead = "InventoryRead";
}

/// <summary>
/// Registers JWT Bearer authentication, policy-based authorization, and per-caller rate limiting.
/// </summary>
public static class SecurityServiceCollectionExtensions
{
    /// <summary>Registers authentication, authorization policies, and rate limiting for the API.</summary>
    /// <param name="services">The service collection to add registrations to.</param>
    /// <param name="configuration">The application configuration containing <c>Authentication</c> settings.</param>
    /// <returns>The service collection, for further registration.</returns>
    public static IServiceCollection AddApiSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AuthOptions.SectionName);
        services.AddOptions<AuthOptions>().Bind(section).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>());

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthOptions>>((jwt, authOptions) =>
            {
                var auth = authOptions.Value;
                jwt.Authority = auth.Authority;
                jwt.Audience = auth.Audience;
                jwt.RequireHttpsMetadata = !new Uri(auth.Authority, UriKind.Absolute).IsLoopback;
                jwt.MapInboundClaims = false;
            });

        var requiredScope = section[nameof(AuthOptions.RequiredScope)] ?? "inventory.read";

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build())
            .AddPolicy(SecurityPolicies.InventoryRead, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireAssertion(context => HasScope(context.User, requiredScope)));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var partitionKey = context.User.FindFirstValue("sub")
                    ?? (context.Connection.RemoteIpAddress is { } ip ? ip.ToString() : "anonymous");

                return RateLimitPartition.GetFixedWindowLimiter(partitionKey, static _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 100,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
        });

        return services;
    }

    internal static bool HasScope(ClaimsPrincipal user, string requiredScope) =>
        user.Claims.Any(c =>
            c.Type is "scope" or "scp" &&
            c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(requiredScope, StringComparer.Ordinal));
}

