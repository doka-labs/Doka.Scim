namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The optional inputs of one account projection: a handover status, the incoming source resource, the
/// changed profile override and the journal entry of a source deletion.</summary>
internal sealed record ScimAccountProjectionOptions(
    bool? HandoverStatus = null,
    ScimResourceSnapshot? Incoming = null,
    string? ChangedOverride = null,
    ScimJournalEntry? Deletion = null
)
{
    internal static ScimAccountProjectionOptions None { get; } = new();
}
