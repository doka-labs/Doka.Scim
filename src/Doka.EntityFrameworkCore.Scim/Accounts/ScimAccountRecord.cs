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
    internal ScimAccountStatusOrigin DesiredOrigin { get; set; }
    internal long? DesiredSourceRevision { get; set; }
    internal long DesiredGeneration { get; set; }
    internal bool? StatusOverride { get; set; }
    internal long? OverrideExpires { get; set; }
    internal string? OverrideSource { get; set; }
    internal string? OverrideTenant { get; set; }
    internal string ProviderRights { get; set; } = "[]";
    internal long Generation { get; set; }
    internal string PolicyFingerprint { get; set; } = string.Empty;
    internal long Revision { get; set; }

    /// <summary>Records the desired status together with the rule and the source revision behind it.</summary>
    internal void Desire(
        bool? value,
        ScimAccountStatusOrigin origin,
        long? sourceRevision
    )
    {
        Desired = value;
        DesiredOrigin = origin;
        DesiredSourceRevision = sourceRevision;
        DesiredGeneration = Generation;
    }

    /// <summary>Returns the id of the record that belongs to an account of a policy target.</summary>
    internal static string KeyFor(
        string tenant,
        string target,
        ScimAccountIdentity identity
    ) => ScimIdentityReservation.KeyFor(
        tenant,
        target,
        ScimIdentityReservation.KeyFor(identity.Key, identity.Incarnation, ""));
}
