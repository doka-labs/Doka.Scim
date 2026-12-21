namespace Doka.Scim.Protocol.Channels;

/// <summary>Compiled form of one configured channel with a field table per granted resource type.</summary>
/// <remarks>
///     WHY: A grant names a resource type by name, and a host can map route groups with different definitions of
///     the same name. The tables are keyed by the definition: the declared catalog types are compiled at the start,
///     and another definition of a granted name is compiled once on first use from the same grant paths, keeping the
///     paths that resolve on it. The schema lookups are filled at compile time and run without allocation.
/// </remarks>
internal sealed class ScimChannelPolicy
{
    private readonly Dictionary<string, ScimChannelResourcePolicy[]> _bySchema = new(StringComparer.Ordinal);

    private readonly HashSet<string> _catalogSchemas = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ScimChannelResourceGrant>> _grants = new(StringComparer.Ordinal);

    private readonly ConditionalWeakTable<ScimResourceTypeDefinition, ScimChannelResourcePolicy> _other = new();

    private readonly Dictionary<ScimResourceTypeDefinition, ScimChannelResourcePolicy> _resources =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets the field tables of the declared catalog types.</summary>
    internal IEnumerable<ScimChannelResourcePolicy> Resources => _resources.Values;

    /// <summary>Checks whether the channel may read an attribute of a resource schema it is granted.</summary>
    /// <remarks>
    ///     A schema that no type of the channel's catalogs uses, such as a discovery schema, is not narrowed.
    /// </remarks>
    internal bool CanReadAttribute(
        string schema,
        string path
    )
    {
        if (!_catalogSchemas.Contains(schema))
        {
            return true;
        }

        if (!_bySchema.TryGetValue(schema, out var policies))
        {
            return false;
        }

        foreach (var policy in policies)
        {
            if (policy.CanReadField(schema, path))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks whether the channel may read a schema; a schema of no catalog type is not narrowed.</summary>
    internal bool CanReadSchema(
        string schema
    )
    {
        if (!_catalogSchemas.Contains(schema))
        {
            return true;
        }

        if (!_bySchema.TryGetValue(schema, out var policies))
        {
            return false;
        }

        foreach (var policy in policies)
        {
            if (policy.CanReadSchema(schema))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Returns the field table of a granted resource type, or null when the type does not exist for the
    /// channel.</summary>
    internal ScimChannelResourcePolicy? For(
        ScimResourceTypeDefinition type
    )
    {
        if (_resources.TryGetValue(type, out var declared))
        {
            return declared;
        }

        return _grants.TryGetValue(type.Name, out var grants)
            ? _other.GetValue(type, other => ScimChannelCompiler.CompileOther(other, grants))
            : null;
    }

    /// <summary>Records a grant so that other definitions of its resource type name can be compiled from it.</summary>
    internal void AddGrant(
        ScimChannelResourceGrant grant
    )
    {
        if (!_grants.TryGetValue(grant.ResourceType, out var grants))
        {
            grants = [];
            _grants.Add(grant.ResourceType, grants);
        }

        grants.Add(grant);
    }

    /// <summary>Records the schemas of a catalog the channel is declared for.</summary>
    internal void AddCatalog(
        ScimResourceCatalog catalog
    )
    {
        foreach (var type in catalog.ResourceTypes)
        {
            _catalogSchemas.Add(type.BaseSchema.Id);
            foreach (var extension in type.Extensions)
            {
                _catalogSchemas.Add(extension.Schema.Id);
            }
        }
    }

    /// <summary>Returns the field table of a type, created empty on first use.</summary>
    internal ScimChannelResourcePolicy Resource(
        ScimResourceTypeDefinition type
    )
    {
        if (!_resources.TryGetValue(type, out var policy))
        {
            policy = new ScimChannelResourcePolicy(type);
            _resources.Add(type, policy);
        }

        return policy;
    }

    /// <summary>Indexes the field tables by the schemas their types use.</summary>
    internal void Seal()
    {
        _bySchema.Clear();
        foreach (var schema in _catalogSchemas)
        {
            var policies = _resources
                .Values
                .Where(policy => policy.Type.BaseSchema.Id == schema
                    || policy.Type.Extensions.Any(extension => extension.Schema.Id == schema))
                .ToArray();

            if (policies.Length != 0)
            {
                _bySchema.Add(schema, policies);
            }
        }
    }
}
