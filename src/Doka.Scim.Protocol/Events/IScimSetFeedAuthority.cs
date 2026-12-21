namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Resolves feed permissions, approved tenants, sources, recipients, keys and purposes from current host
///     identity.
/// </summary>
[PublicAPI]
public interface IScimSetFeedAuthority
{
    /// <summary>
    ///     Evaluates current access to the named feed and operation within the authenticated caller's installation.
    /// </summary>
    Task<ScimSetFeedGrant?> ResolveAsync(
        ClaimsPrincipal caller,
        string feedId,
        ScimSetFeedOperation operation,
        CancellationToken cancellationToken
    );
}
