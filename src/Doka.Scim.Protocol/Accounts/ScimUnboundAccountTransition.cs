namespace Doka.Scim.Protocol.Accounts;

/// <summary>
///     A source-scoped snapshot of one live, unbound subject awaiting an approved host mapping generation.
/// </summary>
[PublicAPI]
public sealed record ScimUnboundAccountTransition(
    string Tenant,
    string Source,
    string Target,
    string UserId,
    long PriorGeneration,
    long ProposedGeneration,
    long LinkRevision,
    long ResourceRevision
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimUnboundAccountTransition);
}
