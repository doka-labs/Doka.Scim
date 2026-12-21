namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     The claims of a bearer token that the provider accepts: issuer, audience and an expiry at the last instant a
/// <see cref="DateTimeOffset" /> represents, so that hosts with a clock moved far ahead still accept it.
/// </summary>
internal static class ScimTestTokens
{
    /// <summary>Returns the issuer, audience and expiry claims of an accepted test token.</summary>
    internal static Claim[] Valid() =>
    [
        new("iss", "https://issuer.example"),
        new("aud", "https://scim.example"),
        new("exp", "253402300799"),
    ];
}
