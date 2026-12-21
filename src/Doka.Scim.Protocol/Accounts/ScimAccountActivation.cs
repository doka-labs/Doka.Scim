namespace Doka.Scim.Protocol.Accounts;

/// <summary>
///     Observed live source revision and registered mapping generation for the first processing of this subject.
/// </summary>
[PublicAPI]
public sealed record ScimAccountActivation(
    string Tenant,
    string Source,
    string Target,
    string UserId,
    long ProposedGeneration,
    long ResourceRevision
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimAccountActivation);
}
