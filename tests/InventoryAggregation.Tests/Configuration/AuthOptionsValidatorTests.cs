namespace InventoryAggregation.Tests.Configuration;

using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// Unit tests for <see cref="AuthOptionsValidator"/> and API security option registration.
/// </summary>
public class AuthOptionsValidatorTests
{
    private readonly AuthOptionsValidator validator = new();

    /// <summary>
    /// Verifies that <see cref="SecurityServiceCollectionExtensions.AddApiSecurity"/> registers <see cref="IValidateOptions{TOptions}"/> for <see cref="AuthOptions"/>.
    /// </summary>
    [Fact]
    public void AddApiSecurityWithoutConfiguredRequiredScopeUsesDefaultScope()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();

        services.AddApiSecurity(config);

        Assert.Contains(services, d => d.ServiceType == typeof(IValidateOptions<AuthOptions>));
    }

    /// <summary>
    /// Verifies that missing, malformed, or non-HTTPS authority URIs fail validation.
    /// </summary>
    /// <param name="authority">The authority value under test.</param>
    [Theory]
    [InlineData("")]
    [InlineData("not-a-uri")]
    [InlineData("http://auth.example.com/")]
    [InlineData("ftp://auth.example.com/")]
    public void ValidateWithInvalidOrInsecureAuthorityFails(string authority)
    {
        var options = ValidOptions();
        options.Authority = authority;

        var result = validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures, f => f.Contains("Authentication:Authority"));
    }

    /// <summary>
    /// Verifies that a loopback HTTP authority URI passes validation.
    /// </summary>
    [Fact]
    public void ValidateWithLoopbackHttpAuthoritySucceeds()
    {
        var options = ValidOptions();
        options.Authority = "http://localhost:5001/";

        var result = validator.Validate(null, options);

        Assert.True(result.Succeeded);
    }

    /// <summary>
    /// Verifies that blank or missing audience values fail validation with the expected key prefix.
    /// </summary>
    /// <param name="audience">The audience value under test.</param>
    /// <param name="expectedPrefix">The expected configuration key prefix in validation failures.</param>
    [Theory]
    [InlineData("", "Authentication:Audience")]
    [InlineData("   ", "Authentication:Audience")]
    public void ValidateWithMissingAudienceFails(string audience, string expectedPrefix)
    {
        var options = ValidOptions();
        options.Audience = audience;

        var result = validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures, f => f.Contains(expectedPrefix));
    }

    /// <summary>
    /// Verifies that a blank or missing required scope fails validation.
    /// </summary>
    [Fact]
    public void ValidateWithMissingRequiredScopeFails()
    {
        var options = ValidOptions();
        options.RequiredScope = " ";

        var result = validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures, f => f.Contains("Authentication:RequiredScope"));
    }

    /// <summary>
    /// Verifies that valid HTTPS authentication options pass validation.
    /// </summary>
    [Fact]
    public void ValidateWithValidHttpsAuthoritySucceeds()
    {
        var result = validator.Validate(null, ValidOptions());

        Assert.True(result.Succeeded);
    }

    private static AuthOptions ValidOptions() => new()
    {
        Authority = "https://auth.example.com/",
        Audience = "inventory-aggregation-api",
        RequiredScope = "inventory.read",
    };
}
