namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Protected private attribute assignments for one schema-registered source resource.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimPrivateAttributeRecord
{
    /// <summary>Gets the principal resource key in the authoritative source inventory.</summary>
    public string StorageKey { get; internal set; } = "";

    /// <summary>Gets the authenticated, resource-bound protected document.</summary>
    [JsonIgnore]
    public byte[] Envelope { get; internal set; } = [];
}
