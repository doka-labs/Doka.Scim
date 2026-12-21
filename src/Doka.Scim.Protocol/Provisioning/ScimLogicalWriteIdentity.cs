namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Trusted host attribution of retries to one logical operation, client incarnation and authorization epoch.
/// </summary>
/// <remarks>
///     The host must authenticate the operation identifier and advance the epoch whenever write, disclosure or mapping
///     policy changes.
/// </remarks>
[PublicAPI]
public sealed record ScimLogicalWriteIdentity(
    string OperationId,
    string ClientIncarnation,
    string AuthorizationRevision
)
{
    internal bool IsBound => !string.IsNullOrWhiteSpace(OperationId)
        && !string.IsNullOrWhiteSpace(ClientIncarnation)
        && !string.IsNullOrWhiteSpace(AuthorizationRevision);

    /// <inheritdoc />
    public override string ToString() => nameof(ScimLogicalWriteIdentity);
}
