namespace Doka.Scim.Protocol.Provisioning;

/// <summary>What the client agreements read from and record into the binding of one Bulk request.</summary>
/// <remarks>
///     WHY: The delegates read and write the live binding, so a subject bound by one step is visible to the next.
/// </remarks>
internal sealed record ScimBulkAgreementBinding(
    string TenantId,
    string SourceId,
    int MaximumJsonDepth,
    Func<int, ScimMeBinding?> SubjectFor,
    Action<int, ScimMemberCarrierWrite> RecordMemberCarriers,
    Action<int, ScimMemberUse> RecordMemberUse
);
