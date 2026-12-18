namespace InventoryAggregation.Api.Configuration;

/// <summary>
/// JWT Bearer authentication and authorization settings, bound from the <c>Authentication</c> configuration section.
/// </summary>
public sealed class AuthOptions
{
    /// <summary>The configuration section these options are bound from.</summary>
    public const string SectionName = "Authentication";

    /// <summary>Gets or sets OIDC / OAuth 2.0 authority URL used to discover signing keys and validate token issuers.</summary>
    public string Authority { get; set; } = string.Empty;

    /// <summary>Gets or Sets expected <c>aud</c> claim identifying this API.</summary>
    public string Audience { get; set; } = string.Empty;

    /// <summary>Gets or Sets scope required to read inventory aggregation reports.</summary>
    public string RequiredScope { get; set; } = "inventory.read";
}