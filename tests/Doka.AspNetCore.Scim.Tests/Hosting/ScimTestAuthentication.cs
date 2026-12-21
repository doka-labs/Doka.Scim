namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Authentication setups a host can end up with.</summary>
internal enum ScimTestAuthentication
{
    Scheme,
    SchemeWithoutDefault,
    SchemeWithoutMiddleware,
    TwoSchemesWithoutDefault,
    ServicesWithoutScheme,
    None,
    RedirectingCookie,
    ChallengeWithoutHeader,
}
