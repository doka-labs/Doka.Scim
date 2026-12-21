namespace Doka.Scim.Protocol.Events;

/// <summary>
///     Authorizes the coverage of concrete historical corrections and the separately approved manual release.
/// </summary>
[PublicAPI]
public interface IScimPublicationCorrectionAuthority
{
    /// <summary>
    ///     Names active feeds with approved corrections, each under a host actor authorized for recovery.
    /// </summary>
    Task<IReadOnlyList<ScimPublicationRecoveryFeed>> ActiveAsync(
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Evaluates the latest agreement and verifies historical scope, subject, purpose and current caller
    ///     permissions.
    /// </summary>
    Task<ScimPublicationCorrection?> AuthorizeAsync(
        ScimSetFeedGrant feed,
        ScimPublicationBlock block,
        ClaimsPrincipal caller,
        bool manual,
        CancellationToken cancellationToken
    );
}
