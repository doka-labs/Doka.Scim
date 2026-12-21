namespace Doka.Scim.Protocol.Search;

/// <summary>Trusted host inventory, policy revision and client-specific search settings.</summary>
[PublicAPI]
public sealed class ScimSearchGrant
{
    /// <summary>Creates a grant. Supply null for an explicitly authorized full inventory.</summary>
    public ScimSearchGrant(
        IReadOnlyCollection<string>? allowedIds,
        string policyRevision,
        ScimSearchOptions? options = null,
        IEnumerable<ScimSearchFieldProfile>? fieldProfiles = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policyRevision);
        FieldProfiles = fieldProfiles is null
            ? []
            : [.. fieldProfiles];

        var seen = new HashSet<string>(StringComparer.Ordinal);

        // WHY: Hosts compiled without nullable analysis can pass null entries; the guard rejects them here.
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (FieldProfiles.Any(profile => profile is null || profile.Ids.Any(id => !seen.Add(id))))
        {
            throw new ArgumentException("Search field profiles require disjoint object sets.", nameof(fieldProfiles));
        }

        AllowedIds = allowedIds?.ToFrozenSet(StringComparer.Ordinal);
        PolicyRevision = policyRevision;
        Options = options ?? new ScimSearchOptions();
    }

    // WHY: The revision is a fixed reserved value so that continuations issued without a host grant stay valid
    // across requests, restarts and nodes while the caller's read rights stay the same; the search binds those
    // rights next to it. A host grant carries its own revision, which differs from this one and therefore ends
    // such continuations unless the host explicitly accepts this prior revision.
    internal static ScimSearchGrant ImplicitFullInventory { get; } = new(null, "doka.scim:implicit-full-inventory:v1");

    /// <summary>Authorized resource identifiers in this tenant and source.</summary>
    public IReadOnlySet<string>? AllowedIds { get; }

    /// <summary>
    ///     Provides the effective target User grants for relational searches on Enterprise manager.displayName.
    /// </summary>
    public ScimManagerDisplayTargets? ManagerDisplayTargets { get; init; }

    /// <summary>
    ///     Object-specific restrictions beneath this authorized collection, including filters, sort and projection.
    /// </summary>
    public ImmutableArray<ScimSearchFieldProfile> FieldProfiles { get; }

    /// <summary>
    ///     Classifies additional filter operands as confidential in a request URI under the trusted host policy.
    /// </summary>
    /// <remarks>
    ///     Schema and field names use registered spelling. For a base attribute either its unqualified or qualified
    ///     path may impose a restriction.
    /// </remarks>
    public Func<ScimFilterPath, JsonElement, bool>? RestrictsUriFilter { get; init; }

    /// <summary>Changes whenever the effective access policy changes.</summary>
    public string PolicyRevision { get; }

    /// <summary>
    ///     Explicitly retains the seek boundary after authorization changes and reapplies current object, field and
    ///     count grants.
    /// </summary>
    public bool RetainAfterAuthorizationChange { get; init; }

    /// <summary>
    ///     Trusted host proof that a prior revision may continue. A null prior revision denotes a newly visible type.
    /// </summary>
    public Func<string?, bool>? CanContinuePriorRevision { get; init; }

    /// <summary>Explicitly qualified alternate total provider for cursor queries in this host scope.</summary>
    public IScimSearchTotalEstimator? CursorEstimator { get; init; }

    /// <summary>
    ///     Explicitly qualified host view, such as a resource-revision snapshot. Null selects the relational live
    ///     keyset.
    /// </summary>
    public IScimSearchConsistency? Consistency { get; init; }

    /// <summary>Forces durable references even for small continuations.</summary>
    public bool ReferenceOnly { get; init; }

    /// <summary>
    ///     Maximum raw HTTP request target bytes of this binding, or null for the request target limit of the host
    ///     (<c>ScimRequestTargetOptions.MaximumBytes</c>). A value above the host limit has no effect.
    /// </summary>
    public int? MaximumRequestTargetBytes { get; init; }

    /// <summary>Maximum encoded token size agreed with the HTTP host.</summary>
    public int MaximumCursorBytes { get; init; } = 2048;

    /// <summary>Effective settings for this binding.</summary>
    public ScimSearchOptions Options { get; }
}
