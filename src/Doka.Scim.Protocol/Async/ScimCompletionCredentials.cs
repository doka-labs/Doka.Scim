namespace Doka.Scim.Protocol.Async;

/// <summary>Positive host authorization for one native returnable credential in an immutable completion.</summary>
/// <remarks>The callback must authorize every recipient and the given purpose. For JWE it must bind the encryption key
/// to the authorized recipient. A signed-only result requires a qualified confidential retrieval path and no feed.
/// A feed additionally requires JWE and an independent feed disclosure revision. Change that revision on any loss of
/// recipient rights or purpose, and advance Revision whenever grants, keys or transport agreements change.</remarks>
[PublicAPI]
public sealed record ScimCompletionCredentials(
    string Revision,
    Func<ScimCompletionCredentialField, bool> Authorize,
    bool QualifiedConfidentialTransport = false
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimCompletionCredentials);
}
