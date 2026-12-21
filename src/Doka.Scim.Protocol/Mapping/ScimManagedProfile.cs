namespace Doka.Scim.Protocol.Mapping;

/// <summary>Compiled rules for one tenant, target and authorized generation.</summary>
[PublicAPI]
public sealed class ScimManagedProfile<TTarget>
    where TTarget : class
{
    /// <summary>
    ///     Connects strongly typed conversions to explicitly owned fields. An empty source set declares a locally owned
    ///     field.
    /// </summary>
    public ScimManagedProfile(
        string tenant,
        string target,
        long generation,
        ScimProfileProjection<TTarget> projection,
        IEnumerable<ScimProfileOwner> owners
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(generation);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(owners);
        if (projection.ResourceType.BaseSchema.Id != ScimIdentitySchemas.User.Id)
        {
            throw new ArgumentException("Account profiles require a User resource.", nameof(projection));
        }

        Tenant = tenant;
        Target = target;
        Generation = generation;
        Projection = projection;
        var remaining = projection.Destinations.ToHashSet(StringComparer.Ordinal);
        var rules = ImmutableArray.CreateBuilder<ScimProfileOwner>();
        foreach (var owner in owners)
        {
            // WHY: Hosts compiled without nullable analysis can pass null entries; the guard rejects them here.
            // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
            if (owner?.Sources is null
                || !remaining.Remove(owner.Destination))
            {
                throw new ArgumentException(
                    $"Profile mapping '{projection.MappingId}' (generation '{projection.Generation}') contains an "
                    + $"unknown or duplicate ownership declaration at position {rules.Count + 1}.",
                    nameof(owners));
            }

            var sources = owner.Sources.ToImmutableArray();
            if (sources.Any(string.IsNullOrWhiteSpace)
                || sources
                    .Distinct(StringComparer.Ordinal)
                    .Count()
                != sources.Length
                || (sources.Length > 1 && owner.Resolve is null))
            {
                throw new ArgumentException(
                    $"Profile mapping '{projection.MappingId}' (generation '{projection.Generation}') requires an "
                    + $"unambiguous ownership rule for '{owner.Destination}'.",
                    nameof(owners));
            }

            rules.Add(owner with { Sources = sources });
        }

        if (remaining.Count > 0)
        {
            var missing = projection.Destinations.First(remaining.Contains);
            throw new ArgumentException(
                $"Profile mapping '{projection.MappingId}' (generation '{projection.Generation}') is missing the "
                + $"ownership rule for '{missing}'.",
                nameof(owners));
        }

        Owners = rules.ToImmutable();
    }

    /// <summary>Trusted tenant.</summary>
    public string Tenant { get; }

    /// <summary>Application target.</summary>
    public string Target { get; }

    /// <summary>Shared account mapping generation.</summary>
    public long Generation { get; }

    /// <summary>Compiled target-field conversion.</summary>
    public ScimProfileProjection<TTarget> Projection { get; }

    /// <summary>Frozen field ownership rules.</summary>
    public ImmutableArray<ScimProfileOwner> Owners { get; }
}
