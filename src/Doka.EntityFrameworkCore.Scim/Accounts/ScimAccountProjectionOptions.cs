namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The optional inputs of one account projection: a handover status, the incoming source resource, the
/// changed profile override, the journal entry of a source deletion and whether the account enters a new
/// generation.</summary>
internal sealed record ScimAccountProjectionOptions(
    bool? HandoverStatus = null,
    ScimResourceSnapshot? Incoming = null,
    string? ChangedOverride = null,
    ScimJournalEntry? Deletion = null,
    bool AdvancesGeneration = false
)
{
    internal static ScimAccountProjectionOptions None { get; } = new();
}
