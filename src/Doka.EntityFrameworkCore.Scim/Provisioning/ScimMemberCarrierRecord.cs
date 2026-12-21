namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Keyed fingerprints of the elements in which clients with a mirroring member agreement sent their members,
///     for one resource.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimMemberCarrierRecord
{
    /// <summary>Gets the principal resource key in the authoritative source inventory.</summary>
    public string StorageKey { get; internal set; } = "";

    /// <summary>Gets the fingerprints per client and agreed member as a JSON document.</summary>
    public string Carriers { get; internal set; } = "";
}
