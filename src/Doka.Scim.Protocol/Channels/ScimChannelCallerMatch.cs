namespace Doka.Scim.Protocol.Channels;

/// <summary>
///     Identifies the callers of a channel by the token issuer or the authentication scheme together with one claim.
/// </summary>
/// <remarks>Two matches are identical when all four members are equal by ordinal comparison.</remarks>
[PublicAPI]
public sealed record ScimChannelCallerMatch
{
    private ScimChannelCallerMatch(
        string? issuer,
        string? authenticationScheme,
        string claimType,
        string claimValue
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(claimType);
        ArgumentException.ThrowIfNullOrEmpty(claimValue);
        Issuer = issuer;
        AuthenticationScheme = authenticationScheme;
        ClaimType = claimType;
        ClaimValue = claimValue;
    }

    /// <summary>
    ///     Gets the token issuer the claim must come from, or null when the scheme identifies the caller.
    /// </summary>
    public string? Issuer { get; }

    /// <summary>Gets the authentication scheme of the caller, or null when the issuer identifies the caller.</summary>
    public string? AuthenticationScheme { get; }

    /// <summary>Gets the type of the claim that carries the caller value.</summary>
    public string ClaimType { get; }

    /// <summary>Gets the claim value that selects the channel.</summary>
    public string ClaimValue { get; }

    /// <summary>Matches a claim issued by the named token issuer.</summary>
    public static ScimChannelCallerMatch ByIssuer(
        string issuer,
        string claimType,
        string claimValue
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(issuer);

        return new ScimChannelCallerMatch(issuer, null, claimType, claimValue);
    }

    /// <summary>Matches a claim of a caller authenticated by the named scheme.</summary>
    public static ScimChannelCallerMatch ByScheme(
        string authenticationScheme,
        string claimType,
        string claimValue
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(authenticationScheme);

        return new ScimChannelCallerMatch(null, authenticationScheme, claimType, claimValue);
    }
}
