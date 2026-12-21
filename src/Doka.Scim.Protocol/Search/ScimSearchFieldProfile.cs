namespace Doka.Scim.Protocol.Search;

/// <summary>A trusted object set with additional schema and field restrictions under its collection grant.</summary>
[PublicAPI]
public sealed class ScimSearchFieldProfile
{
    /// <summary>Groups resource IDs sharing the same current field visibility.</summary>
    public ScimSearchFieldProfile(
        string policyRevision,
        IEnumerable<string> ids,
        Func<string, bool> allowsSchema,
        Func<string, string, bool> allowsField
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policyRevision);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(allowsSchema);
        ArgumentNullException.ThrowIfNull(allowsField);
        PolicyRevision = policyRevision;
        Ids = ids.ToImmutableHashSet(StringComparer.Ordinal);
        if (Ids.Any(string.IsNullOrEmpty))
        {
            throw new ArgumentException("Expected opaque nonempty resource IDs.", nameof(ids));
        }

        AllowsSchema = allowsSchema;
        AllowsField = allowsField;
    }

    /// <summary>Changes with the host's effective field policy for these objects.</summary>
    public string PolicyRevision { get; }

    /// <summary>Explicit members of this field profile in the current inventory.</summary>
    public ImmutableHashSet<string> Ids { get; }

    /// <summary>Checks an additional schema grant.</summary>
    public Func<string, bool> AllowsSchema { get; }

    /// <summary>Checks an additional field grant.</summary>
    public Func<string, string, bool> AllowsField { get; }
}
