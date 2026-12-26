namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimAccountEvent.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimAccountEvent : IScimAccountState, IScimStorageMetadata
{
    internal ScimAccountEvent(
        string id,
        string accountId,
        string operationId,
        string actor,
        string reason
    )
    {
        Id = id;
        AccountId = accountId;
        OperationId = operationId;
        Actor = actor;
        Reason = reason;
    }

    internal string Id { get; init; }
    internal string AccountId { get; init; }
    internal string OperationId { get; init; }
    internal string Actor { get; init; }
    internal string Reason { get; init; }
    internal long Generation { get; init; }
    internal long TargetRevision { get; init; }
    internal bool? Desired { get; init; }
    internal ScimAccountStatusOrigin DesiredOrigin { get; init; }
    internal long UtcTicks { get; init; }
}
