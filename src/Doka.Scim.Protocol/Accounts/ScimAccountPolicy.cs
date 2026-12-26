namespace Doka.Scim.Protocol.Accounts;

/// <summary>Decisions for one mapping generation on a single tenant and application target.</summary>
[PublicAPI]
public sealed partial class ScimAccountPolicy
{
    /// <summary>Binds trusted source identities and immutable group mappings to their target generation.</summary>
    public ScimAccountPolicy(
        string tenant,
        string target,
        long generation,
        string? leadingSource,
        IEnumerable<ScimGroupRight> rights
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(generation);
        ArgumentNullException.ThrowIfNull(rights);
        Tenant = tenant;
        Target = target;
        Generation = generation;
        LeadingSource = leadingSource;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        Rights = rights.ToImmutableArray();
        if (Rights.Any(rule => string.IsNullOrWhiteSpace(rule.Source)
                || string.IsNullOrWhiteSpace(rule.GroupId)
                || string.IsNullOrWhiteSpace(rule.MappingId)
                || string.IsNullOrWhiteSpace(rule.Right)
                || (rule.Tenant is not null && string.IsNullOrWhiteSpace(rule.Tenant)))
            || Rights
                .GroupBy(rule => (rule.Tenant ?? tenant, rule.Source, rule.GroupId, rule.MappingId, rule.Right))
                .Any(group => group.Count() > 1))
        {
            throw new ArgumentException("Expected unambiguous nonempty group mappings.", nameof(rights));
        }
    }

    /// <summary>The home tenant, which keeps the account records of the target.</summary>
    public string Tenant { get; }

    /// <summary>
    ///     Further tenants whose users link to the accounts of this target. Each is a separate inventory; a tenant
    ///     links at most one user to an account at a time.
    /// </summary>
    public ImmutableArray<string> LinkedTenants
    {
        get;
        init
        {
            if (value.IsDefault
                || value.Any(string.IsNullOrWhiteSpace)
                || value.Contains(Tenant, StringComparer.Ordinal)
                || value
                    .Distinct(StringComparer.Ordinal)
                    .Count()
                != value.Length)
            {
                throw new ArgumentException(
                    "Expected distinct nonempty linked tenants other than the home tenant.",
                    nameof(LinkedTenants));
            }

            field = value;
        }
    } = [];

    /// <summary>
    ///     Optional takeover of an account by a new user whose key matches a linked user in a listed inventory.
    /// </summary>
    public ScimAccountTakeover? Takeover { get; init; }

    /// <summary>Application target.</summary>
    public string Target { get; }

    /// <summary>Approved host policy generation.</summary>
    public long Generation { get; }

    /// <summary>Source that owns status. Null leaves status under local management by default.</summary>
    public string? LeadingSource { get; }

    /// <summary>
    ///     Tenant of the leading source. Set it when several linked tenants use the same source name; null accepts the
    ///     source name in every tenant and refuses a second leader.
    /// </summary>
    public string? LeadingTenant { get; init; }

    /// <summary>Approved group-to-right rules.</summary>
    public ImmutableArray<ScimGroupRight> Rights { get; }

    /// <summary>Initial status of a newly created account when the leader supplied no active attribute.</summary>
    public bool NewAccountActive { get; init; }

    /// <summary>Optional replacement for the existing local status on first binding without active.</summary>
    public bool? ExistingAccountActive { get; init; }

    /// <summary>When set, replaces the last desired status after the leader removes active.</summary>
    public bool? RemovedActiveStatus { get; init; }

    /// <summary>Desired status after an explicitly removed leader. Null preserves the prior desired status.</summary>
    public bool? LostLeaderStatus { get; init; } = false;

    /// <summary>Pauses this source's contributions when it explicitly supplies active=false.</summary>
    public bool PauseWhenInactive { get; init; } = true;

    /// <summary>Retains the committed pause when active is removed.</summary>
    public bool RetainPauseWhenMissing { get; init; } = true;

    /// <summary>Allows released contributions on unassigned active without a pause.</summary>
    public bool IncludeWhenMissing { get; init; } = true;

    /// <summary>Allows an automatic resolver to run again after an explicit detach.</summary>
    public bool AutomaticallyRelink { get; init; }

    /// <summary>
    ///     Asks a registered atomic ownership-checking host adapter to delete the account on final source deletion.
    /// </summary>
    public bool DeleteOwnedAccountOnLastSource { get; init; }

    /// <summary>What this generation does with rights whose group mapping it removes or narrows.</summary>
    public ScimWithdrawnRightsRule WithdrawnRights
    {
        get;
        init => field = Enum.IsDefined(value)
            ? value
            : throw new ArgumentOutOfRangeException(nameof(WithdrawnRights));
    }

    /// <summary>
    ///     Optional retention of account data that no longer has an effect. Null keeps it until an explicit erasure.
    ///     A changed retention needs no new generation.
    /// </summary>
    public ScimAccountRetention? Retention { get; init; }

    /// <summary>Pass withdrawn provider grants to an explicit host ownership-transfer operation on detach.</summary>
    public bool TransferWithdrawnRightsOnDetach { get; init; }

    /// <summary>Optional host marker when an account link is explicitly detached.</summary>
    public ScimAccountDetachMarker DetachMarker { get; init; }

    /// <summary>Optional marker raised on a source deletion.</summary>
    public ScimAccountDeletionMarker DeletionMarker { get; init; }

    /// <summary>
    ///     Explicitly releases the deleted source and User id to the separate account target's lifecycle handler.
    /// </summary>
    public bool ReleaseDeletionOriginToTarget { get; init; }

    /// <summary>
    ///     Optional replacement for the last provider-desired status handed over on removal of the final status
    ///     mapping.
    /// </summary>
    public Func<bool?, ScimLocalAccount, bool?>? HandoverStatus { get; init; }

    /// <summary>Explicit deterministic status aggregation across active links.</summary>
    public Func<IReadOnlyList<ScimAccountStatusSource>, bool?, bool?>? AggregateStatus { get; init; }

    /// <summary>Explicit aggregation policy, limited to rights supported by eligible SCIM contributions.</summary>
    public Func<IReadOnlyList<ScimAccountContribution>, IEnumerable<string>>? AggregateRights { get; init; }

    /// <summary>Gets whether the users of a tenant link to the accounts of this target.</summary>
    internal bool Covers(
        string tenant
    ) => tenant == Tenant || LinkedTenants.Contains(tenant, StringComparer.Ordinal);

    /// <summary>Gets whether the users of a source decide the account status.</summary>
    internal bool Leads(
        string tenant,
        string source
    ) => source == LeadingSource && (LeadingTenant is null || tenant == LeadingTenant);

    /// <summary>Gets the tenant of a group mapping, which defaults to the home tenant.</summary>
    internal string TenantOf(
        ScimGroupRight rule
    ) => rule.Tenant ?? Tenant;
}
