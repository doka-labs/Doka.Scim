namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Identifies the particular registration and local account receiving a derived manager field.</summary>
[PublicAPI]
public sealed class ScimProfileManagerRecipient
{
    internal ScimProfileManagerRecipient(
        string mappingId,
        string mappingGeneration,
        string? target = null,
        long? targetGeneration = null,
        ScimAccountIdentity? account = null
    )
    {
        MappingId = mappingId;
        MappingGeneration = mappingGeneration;
        Target = target;
        TargetGeneration = targetGeneration;
        Account = account;
    }

    /// <summary>Stable profile mapping identity. For a lightweight mapping its ID and generation must identify one
    /// authorized receiver.</summary>
    public string MappingId { get; }

    /// <summary>Generation of the compiled field projection.</summary>
    public string MappingGeneration { get; }

    /// <summary>Named target in a managed account integration.</summary>
    public string? Target { get; }

    /// <summary>Authorized generation of the target account policy.</summary>
    public long? TargetGeneration { get; }

    /// <summary>Resolved local account key and incarnation in a managed account integration.</summary>
    public ScimAccountIdentity? Account { get; }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimProfileManagerRecipient);
}
