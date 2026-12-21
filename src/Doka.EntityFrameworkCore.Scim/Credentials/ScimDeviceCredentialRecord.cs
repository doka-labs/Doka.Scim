namespace Doka.EntityFrameworkCore.Scim;

/// <summary>A sealed scalar device credential owned by exactly one source resource.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimDeviceCredentialRecord
{
    /// <summary>Gets the digest identifying the exact scoped resource and schema-qualified field.</summary>
    public string CredentialKey { get; internal set; } = "";

    /// <summary>Gets the internal source-scoped resource key.</summary>
    public string StorageKey { get; internal set; } = "";

    /// <summary>Gets the authoritative schema URI.</summary>
    public string SchemaId { get; internal set; } = "";

    /// <summary>Gets the canonical field name within its schema.</summary>
    public string Attribute { get; internal set; } = "";

    /// <summary>Gets whether this field is eligible for explicitly authorized presentation.</summary>
    public bool Returnable { get; internal set; }

    /// <summary>Gets the operation that assigned the current field value.</summary>
    public string AssignmentId { get; internal set; } = "";

    /// <summary>Gets the protected payload bound to this resource, field and source.</summary>
    [JsonIgnore]
    public byte[] Ciphertext { get; internal set; } = [];
}
