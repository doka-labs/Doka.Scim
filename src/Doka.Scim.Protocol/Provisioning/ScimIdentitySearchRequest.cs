namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Authorized search request. AllowedIds is empty for no object access and null for an explicit full-inventory
///     grant.
/// </summary>
[PublicAPI]
public sealed record ScimIdentitySearchRequest(
    ScimProvisioningScope Scope,
    ScimResourceTypeDefinition ResourceType,
    ScimFilter? Filter,
    string? SortBy,
    bool Descending,
    long StartIndex,
    int Count,
    bool IncludeTotal,
    ScimSearchPosition? After,
    Func<string, string, bool> CanReadField,
    IReadOnlyCollection<string>? AllowedIds,
    bool Backward = false,
    Func<string, bool>? CanReadSchema = null,
    IScimSearchTotalEstimator? Estimator = null,
    string? VersionVariant = null,
    IReadOnlyList<ScimSearchFieldVariant>? FieldVariants = null,
    long? MaximumMatchingResources = null
)
{
    /// <summary>
    ///     Provides the effective target User grants for relational searches on Enterprise manager.displayName.
    /// </summary>
    public ScimManagerDisplayTargets? ManagerDisplayTargets { get; init; }

    internal Func<string, string, bool>? IncludeInSnapshot { get; init; }

    internal bool CanReturnField(
        string schema,
        string path
    ) => CanReadField(schema, path) && (IncludeInSnapshot?.Invoke(schema, path) ?? true);

    /// <inheritdoc />
    public override string ToString() => nameof(ScimIdentitySearchRequest);
}
