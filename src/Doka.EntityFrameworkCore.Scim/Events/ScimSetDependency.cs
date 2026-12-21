namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for a feed-scoped durable SET prerequisite in host-generated EF models.</summary>
[PrimaryKey(nameof(Dependent), nameof(Required))]
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimSetDependency : IScimStorageMetadata
{
    internal ScimSetDependency() { }
    internal string Dependent { get; set; } = string.Empty;
    internal string Required { get; set; } = string.Empty;
    internal string? Evidence { get; set; }
}
