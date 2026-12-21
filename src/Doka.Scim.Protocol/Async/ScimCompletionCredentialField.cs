namespace Doka.Scim.Protocol.Async;

/// <summary>
///     Actual subject, requester, operation, authorized result channel and attribute being considered for release.
/// </summary>
[PublicAPI]
public sealed record ScimCompletionCredentialField(
    ClaimsPrincipal Caller,
    ScimAsyncGrant Grant,
    string TransactionId,
    string Method,
    string SubjectId,
    string SchemaId,
    string Attribute,
    bool Historical
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimCompletionCredentialField);
}
