namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
/// The store revision a complete run planned a removal on, and the operations the run committed since.
/// </summary>
/// <remarks>
///     WHY: The Group writes of a run also advance the revisions of its Users, so an advanced revision alone proves no
///     foreign change. The journal names the operation of every advance, and the run knows its own operations.
/// </remarks>
/// <param name="Revision">
/// The revision, or null for a resource that was created while the run read the inventory.
/// </param>
/// <param name="OwnOperations">The ids of the operations the run committed so far.</param>
internal sealed record ScimPlannedRevision(
    long? Revision,
    IReadOnlySet<string> OwnOperations
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimPlannedRevision);
}
