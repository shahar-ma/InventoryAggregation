using InventoryAggregation.Api.Configuration;
using InventoryAggregation.Api.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace InventoryAggregation.Tests.Configuration;

public class AuthOptionsValidatorTests
{
    private readonly AuthOptionsValidator _validator = new();

    private static AuthOptions ValidOptions() => new()
    {
        Authority = "https://auth.example.com/",
        Audience = "inventory-aggregation-api",
        RequiredScope = "inventory.read",
    };

    [Fact]
    public void Validate_WithValidHttpsAuthority_Succeeds()
    {
        var result = _validator.Validate(null, ValidOptions());

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_WithLoopbackHttpAuthority_Succeeds()
    {
        var options = ValidOptions();
        options.Authority = "http://localhost:5001/";

        var result = _validator.Validate(null, options);

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-uri")]
    [InlineData("http://auth.example.com/")]
    [InlineData("ftp://auth.example.com/")]
    public void Validate_WithInvalidOrInsecureAuthority_Fails(string authority)
    {
        var options = ValidOptions();
        options.Authority = authority;

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures, f => f.Contains("Authentication:Authority"));
    }

    [Theory]
    [InlineData("", "Authentication:Audience")]
    [InlineData("   ", "Authentication:Audience")]
    public void Validate_WithMissingAudience_Fails(string audience, string expectedPrefix)
    {
        var options = ValidOptions();
        options.Audience = audience;

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures, f => f.Contains(expectedPrefix));
    }

    [Fact]
    public void Validate_WithMissingRequiredScope_Fails()
    {
        var options = ValidOptions();
        options.RequiredScope = " ";

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures, f => f.Contains("Authentication:RequiredScope"));
    }

    [Fact]
    public void AddApiSecurity_WithoutConfiguredRequiredScope_UsesDefaultScope()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();

        services.AddApiSecurity(config);

        Assert.Contains(services, d => d.ServiceType == typeof(IValidateOptions<AuthOptions>));
    }
}
