namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimAccountRecord.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimAccountRecord : IScimAccountState, IScimStorageMetadata
{
    internal ScimAccountRecord(
        string targetScopeKey,
        string id,
        string tenant,
        string target,
        string account,
        string incarnation
    )
    {
        TargetScopeKey = targetScopeKey;
        Id = id;
        Tenant = tenant;
        Target = target;
        Account = account;
        Incarnation = incarnation;
    }

    internal string TargetScopeKey { get; init; }
    internal string Id { get; init; }
    internal string Tenant { get; init; }
    internal string Target { get; init; }
    internal string Account { get; init; }
    internal string Incarnation { get; init; }
    internal bool StatusManaged { get; set; }
    internal bool? Desired { get; set; }
    internal bool? StatusOverride { get; set; }
    internal long? OverrideExpires { get; set; }
    internal string? OverrideSource { get; set; }
    internal string? OverrideTenant { get; set; }
    internal string ProviderRights { get; set; } = "[]";
    internal long Generation { get; set; }
    internal long Revision { get; set; }
}
