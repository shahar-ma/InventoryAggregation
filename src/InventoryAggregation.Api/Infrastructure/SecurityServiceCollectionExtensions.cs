namespace InventoryAggregation.Api.Infrastructure;

using System.Security.Claims;
using System.Threading.RateLimiting;
using InventoryAggregation.Api.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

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

    /// <summary>
    /// Determines whether the specified <see cref="ClaimsPrincipal"/> contains a <c>scope</c> or <c>scp</c> claim
    /// that includes <paramref name="requiredScope"/> as a space-delimited token.
    /// </summary>
    /// <param name="user">The claims principal to inspect for scope claims.</param>
    /// <param name="requiredScope">The exact scope value required by the caller.</param>
    /// <returns>
    /// <see langword="true"/> if a matching scope claim contains <paramref name="requiredScope"/>; otherwise, <see langword="false"/>.
    /// </returns>
    internal static bool HasScope(ClaimsPrincipal user, string requiredScope) =>
        user.Claims.Any(c =>
            c.Type is "scope" or "scp" &&
            c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(requiredScope, StringComparer.Ordinal));
}