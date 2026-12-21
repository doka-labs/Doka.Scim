namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for a durable publisher acceptance of a committed application effect.</summary>
[PrimaryKey(nameof(Key))]
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimLifecycleReceipt : IScimStorageMetadata
{
    internal ScimLifecycleReceipt() { }
    internal string Key { get; set; } = string.Empty;
    internal string Stream { get; set; } = string.Empty;
    internal long Sequence { get; set; }
    internal string Fingerprint { get; set; } = string.Empty;
    internal string Jti { get; set; } = string.Empty;
}
