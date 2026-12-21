namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimTargetProofRow.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimTargetProofRow : IScimStorageMetadata
{
    internal ScimTargetProofRow(
        string id,
        string stream,
        long sequence,
        Guid evidence,
        Guid incarnation,
        bool exists
    )
    {
        Id = id;
        Stream = stream;
        Sequence = sequence;
        Evidence = evidence;
        Incarnation = incarnation;
        Exists = exists;
    }

    internal string Id { get; init; }
    internal string Stream { get; init; }
    internal long Sequence { get; init; }
    internal Guid Evidence { get; init; }
    internal Guid Incarnation { get; init; }
    internal bool Exists { get; init; }
    internal long? Revision { get; init; }
    internal string? ManagementMarker { get; init; }
}
