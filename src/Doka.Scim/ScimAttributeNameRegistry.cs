namespace Doka.Scim;

/// <summary>Resolves local attribute names within one schema or complex attribute.</summary>
[PublicAPI]
public sealed class ScimAttributeNameRegistry
{
    private readonly FrozenSet<string> _names;

    /// <summary>Registers the canonical spellings for this scope.</summary>
    /// <param name="names">Ordinary local attribute names declared by the schema.</param>
    /// <param name="definesReferenceSubAttribute">
    ///     Whether the schema declares the standard $ref sub-attribute here.
    /// </param>
    /// <exception cref="ArgumentException">An ordinary name is invalid or duplicates another registration.</exception>
    public ScimAttributeNameRegistry(
        IEnumerable<string> names,
        bool definesReferenceSubAttribute = false
    )
    {
        ArgumentNullException.ThrowIfNull(names);
        HashSet<string> registered = new(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            if (!ScimAttributeName.IsValid(name)
                || !registered.Add(name))
            {
                throw new ArgumentException("Expected unique, valid local SCIM attribute names.", nameof(names));
            }
        }

        if (definesReferenceSubAttribute)
        {
            registered.Add(ScimAttributeNames.Ref);
        }

        _names = registered.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Resolves a decoded local name to the spelling declared in this scope.</summary>
    /// <param name="name">The name supplied by the caller.</param>
    /// <param name="canonicalName">The registered name when found.</param>
    /// <returns>True when this scope contains the requested attribute.</returns>
    public bool TryResolve(
        string? name,
        [NotNullWhen(true)] out string? canonicalName
    )
    {
        if (name is null
            || (!ScimAttributeName.IsValid(name)
                && !name.Equals(ScimAttributeNames.Ref, StringComparison.OrdinalIgnoreCase)))
        {
            canonicalName = null;
            return false;
        }

        return _names.TryGetValue(name, out canonicalName);
    }
}
