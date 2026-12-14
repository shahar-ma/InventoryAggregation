using Microsoft.Extensions.Options;

namespace InventoryAggregation.Api.Configuration;

/// <summary>
/// Fails fast at startup on missing or unsafe JWT authentication settings.
/// </summary>
public sealed class AuthOptionsValidator : IValidateOptions<AuthOptions>
{
    /// <summary>Checks that the configured authentication settings are valid and safe.</summary>
    /// <param name="name">The name of the options instance being validated, if any.</param>
    /// <param name="options">The options instance to validate.</param>
    /// <returns>Success when all settings are valid; otherwise, the validation failures.</returns>
    public ValidateOptionsResult Validate(string? name, AuthOptions options)
    {
        const string Prefix = AuthOptions.SectionName;
        var failures = new List<string>();

        if (!Uri.TryCreate(options.Authority, UriKind.Absolute, out var authorityUri) || !IsPermittedScheme(authorityUri))
        {
            failures.Add($"{Prefix}:Authority must be an absolute https URL (http is only accepted for loopback hosts).");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add($"{Prefix}:Audience is required.");
        }

        if (string.IsNullOrWhiteSpace(options.RequiredScope))
        {
            failures.Add($"{Prefix}:RequiredScope is required.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsPermittedScheme(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
}

