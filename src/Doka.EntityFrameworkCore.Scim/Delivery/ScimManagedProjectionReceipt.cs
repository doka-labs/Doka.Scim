namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimManagedProjectionReceipt.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimManagedProjectionReceipt : IScimDeliveryState, IScimStorageMetadata
{
    internal ScimManagedProjectionReceipt(
        string id,
        string operation
    )
    {
        Id = id;
        Operation = operation;
    }

    internal string Id { get; init; }
    internal string Operation { get; init; }
}
