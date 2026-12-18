namespace InventoryAggregation.Tests.Configuration;

using System.Diagnostics.CodeAnalysis;
using InventoryAggregation.Api.Configuration;
using Microsoft.Extensions.Options;

/// <summary>
/// Verifies that valid HTTPS authentication options pass validation.
/// </summary>
public class InventoryApiOptionsValidatorTests
{
    private static readonly Dictionary<string, Action<InventoryApiOptions>> ScenarioMutations =
        new()
        {
            ["api-key-control-char"] = o => o.ApiKey = "abc\ndef",
            ["api-key-empty"] = o => o.ApiKey = "  ",
            ["attempt-timeout-zero"] = o => o.Resilience.AttemptTimeout = TimeSpan.Zero,
            ["base-url-empty"] = o => o.BaseUrl = string.Empty,
            ["base-url-ftp"] = o => o.BaseUrl = "ftp://localhost/",
            ["base-url-http-remote"] = o => o.BaseUrl = "http://inventory.example.com/",
            ["base-url-relative"] = o => o.BaseUrl = "/api",
            ["break-too-short"] = o => o.Resilience.BreakerBreakDuration = TimeSpan.FromMilliseconds(100),
            ["cache-negative"] = o => o.CacheDuration = TimeSpan.FromSeconds(-1),
            ["concurrency-high"] = o => o.MaxConcurrentRequests = 17,
            ["concurrency-low"] = o => o.MaxConcurrentRequests = 0,
            ["failure-retry-delay-negative"] = o => o.FailureRetryDelay = TimeSpan.FromSeconds(-1),
            ["header-empty"] = o => o.ApiKeyHeaderName = string.Empty,
            ["header-invalid"] = o => o.ApiKeyHeaderName = "X Api Key",
            ["max-pages-high"] = o => o.MaxPages = 10_001,
            ["max-pages-low"] = o => o.MaxPages = 0,
            ["page-attempts-high"] = o => o.MaxPageAttempts = 11,
            ["page-attempts-low"] = o => o.MaxPageAttempts = 0,
            ["page-size-high"] = o => o.PageSize = 26,
            ["page-size-low"] = o => o.PageSize = 0,
            ["ratio-high"] = o => o.Resilience.BreakerFailureRatio = 1.5,
            ["ratio-zero"] = o => o.Resilience.BreakerFailureRatio = 0,
            ["retries-high"] = o => o.Resilience.MaxRetryAttempts = 11,
            ["retries-low"] = o => o.Resilience.MaxRetryAttempts = 0,
            ["retry-delay-zero"] = o => o.Resilience.RetryDelay = TimeSpan.Zero,
            ["sampling-too-short"] = o => o.Resilience.BreakerSamplingDuration = o.Resilience.AttemptTimeout,
            ["throughput-low"] = o => o.Resilience.BreakerMinimumThroughput = 1,
            ["total-timeout-not-greater"] = o => o.Resilience.TotalTimeout = o.Resilience.AttemptTimeout,
        };

    private readonly InventoryApiOptionsValidator sut = new();

    /// <summary>
    /// Verifies that compatible combinations of cache duration and stale window pass validation.
    /// </summary>
    /// <param name="cacheDuration">The cache duration string parsed into a <see cref="TimeSpan"/>.</param>
    /// <param name="maxStale">The maximum stale duration string parsed into a <see cref="TimeSpan"/>.</param>
    [Theory]
    [InlineData("00:05:00", "00:15:00")] // stale window on top of a positive cache duration
    [InlineData("00:05:00", "00:00:00")] // stale serving off
    [InlineData("00:00:00", "00:00:00")] // caching off entirely
    public void ValidateAcceptsConsistentCacheAndStaleSettings(string cacheDuration, string maxStale)
    {
        var options = new InventoryApiOptions
        {
            BaseUrl = "https://inventory.example.com/",
            ApiKey = "secret",
            CacheDuration = TimeSpan.Parse(cacheDuration, System.Globalization.CultureInfo.InvariantCulture),
            MaxStale = TimeSpan.Parse(maxStale, System.Globalization.CultureInfo.InvariantCulture),
        };

        Assert.True(sut.Validate(null, options).Succeeded);
    }

    /// <summary>
    /// Verifies that default options with a valid base URL and API key pass validation.
    /// </summary>
    [Fact]
    public void ValidateAcceptsTheDefaultsPlusABaseUrlAndKey() =>
    Assert.True(sut.Validate(null, Valid()).Succeeded);

    /// <summary>
    /// Verifies that setting cache duration and failure retry delay to <see cref="TimeSpan.Zero"/> is permitted.
    /// </summary>
    [Fact]
    public void ValidateAllowsCachingAndFailureRetryDelayToBeDisabledWithZero()
    {
        var options = Valid();
        options.CacheDuration = TimeSpan.Zero;
        options.FailureRetryDelay = TimeSpan.Zero;

        Assert.True(sut.Validate(null, options).Succeeded);
    }

    /// <summary>
    /// Verifies that plain HTTP URLs are allowed for loopback hosts.
    /// </summary>
    /// <param name="baseUrl">The loopback base URL under test.</param>
    [Theory]
    [InlineData("http://localhost:5000/")]
    [InlineData("http://127.0.0.1/")]
    public void ValidateAllowsPlainHttpForLoopbackHosts(string baseUrl)
    {
        var options = Valid();
        options.BaseUrl = baseUrl;

        Assert.True(sut.Validate(null, options).Succeeded);
    }

    /// <summary>
    /// Verifies that a negative stale duration reports a negative value error when caching is disabled.
    /// </summary>
    [Fact]
    public void ValidateRejectsANegativeMaxStaleWithoutAlsoReportingTheCachingRelationship()
    {
        var options = new InventoryApiOptions
        {
            BaseUrl = "https://inventory.example.com/",
            ApiKey = "secret",
            CacheDuration = TimeSpan.Zero,
            MaxStale = TimeSpan.FromMinutes(-1),
        };

        ValidateOptionsResult result = sut.Validate(null, options);

        var failure = Assert.Single(result.Failures!);
        Assert.Contains("MaxStale must not be negative", failure);
    }

    /// <summary>
    /// Verifies that a positive stale duration is rejected when caching is disabled.
    /// </summary>
    [Fact]
    public void ValidateRejectsServingStaleDataWhenCachingIsDisabled()
    {
        var options = new InventoryApiOptions
        {
            BaseUrl = "https://inventory.example.com/",
            ApiKey = "secret",
            CacheDuration = TimeSpan.Zero,
            MaxStale = TimeSpan.FromMinutes(15),
        };

        var result = sut.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures, failure => failure.Contains("MaxStale requires a positive CacheDuration"));
    }

    /// <summary>
    /// Verifies that invalid or unsafe option combinations fail validation with the expected error fragment.
    /// </summary>
    /// <param name="scenario">The name of the invalid options scenario to apply.</param>
    /// <param name="expectedFragment">The expected substring in the validation failure message.</param>
    [Theory]
    [InlineData("base-url-empty", "InventoryApi:BaseUrl")]
    [InlineData("base-url-relative", "InventoryApi:BaseUrl")]
    [InlineData("base-url-http-remote", "InventoryApi:BaseUrl")]
    [InlineData("base-url-ftp", "InventoryApi:BaseUrl")]
    [InlineData("api-key-empty", "InventoryApi:ApiKey")]
    [InlineData("api-key-control-char", "InventoryApi:ApiKey")]
    [InlineData("header-empty", "ApiKeyHeaderName")]
    [InlineData("header-invalid", "ApiKeyHeaderName")]
    [InlineData("page-size-low", "PageSize")]
    [InlineData("page-size-high", "PageSize")]
    [InlineData("concurrency-low", "MaxConcurrentRequests")]
    [InlineData("concurrency-high", "MaxConcurrentRequests")]
    [InlineData("max-pages-low", "MaxPages")]
    [InlineData("max-pages-high", "MaxPages")]
    [InlineData("page-attempts-low", "MaxPageAttempts")]
    [InlineData("page-attempts-high", "MaxPageAttempts")]
    [InlineData("cache-negative", "CacheDuration")]
    [InlineData("failure-retry-delay-negative", "FailureRetryDelay")]
    [InlineData("retries-low", "MaxRetryAttempts")]
    [InlineData("retries-high", "MaxRetryAttempts")]
    [InlineData("retry-delay-zero", "RetryDelay")]
    [InlineData("attempt-timeout-zero", "AttemptTimeout must be positive")]
    [InlineData("total-timeout-not-greater", "TotalTimeout")]
    [InlineData("ratio-zero", "BreakerFailureRatio")]
    [InlineData("ratio-high", "BreakerFailureRatio")]
    [InlineData("throughput-low", "BreakerMinimumThroughput")]
    [InlineData("sampling-too-short", "BreakerSamplingDuration")]
    [InlineData("break-too-short", "BreakerBreakDuration")]
    public void ValidateRejectsUnsafeOrUnusableSettings(string scenario, string expectedFragment)
    {
        var options = Valid();
        Apply(scenario, options);

        var result = sut.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures, failure => failure.Contains(expectedFragment));
    }

    /// <summary>
    /// Verifies that an unknown scenario name throws <see cref="ArgumentOutOfRangeException"/>.
    /// </summary>
    [Fact]
    [ExcludeFromCodeCoverage]
    public void ValidateRejectsUnsafeOrUnusableSettingsThrows()
    {
        var options = Valid();
        Assert.Throws<ArgumentOutOfRangeException>(() => Apply("Invalid", options));
    }

    /// <summary>
    /// Verifies that validation collects and returns all independent configuration failures at once.
    /// </summary>
    [Fact]
    public void ValidateReportsEveryProblemAtOnce()
    {
        var options = new InventoryApiOptions { BaseUrl = string.Empty, ApiKey = string.Empty };

        var result = sut.Validate(null, options);

        Assert.Equal(2, result.Failures!.Count());
    }

    private static void Apply(string scenario, InventoryApiOptions options)
    {
        if (ScenarioMutations.TryGetValue(scenario, out var mutate))
        {
            mutate(options);
            return;
        }

        throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "Unknown scenario.");
    }

    private static InventoryApiOptions Valid() => new() { BaseUrl = "https://inventory.example.com/", ApiKey = "secret" };
}
