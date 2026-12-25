namespace Doka.EntityFrameworkCore.Scim;

/// <summary>One validated resource change as a mapping receives it. Protected credentials are left out.</summary>
/// <param name="Type">The resource type of the changed resource.</param>
/// <param name="ResourceId">The SCIM id of the changed resource.</param>
/// <param name="Operation">The write: <c>create</c>, <c>replace</c>, <c>patch</c> or <c>delete</c>.</param>
/// <param name="OperationId">The operation id that the journal entry of this write carries.</param>
/// <param name="PreviousRevision">The resource revision before the change. Null for a creation.</param>
/// <param name="Revision">The internal resource revision after the change. It is no ETag.</param>
/// <param name="Changed">The time of the change that the journal entry carries.</param>
/// <param name="ChangedAttributes">The attribute paths the change altered, as the journal names them.</param>
/// <param name="Before">The state before the change. Null for a creation.</param>
/// <param name="After">The state after the change. Null for a deletion.</param>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimResourceChange(
    ScimResourceTypeDefinition Type,
    string ResourceId,
    string Operation,
    string OperationId,
    long? PreviousRevision,
    long Revision,
    DateTimeOffset Changed,
    IReadOnlyList<string> ChangedAttributes,
    ScimResourceSnapshot? Before,
    ScimResourceSnapshot? After
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimResourceChange);
}
