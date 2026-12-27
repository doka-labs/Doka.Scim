namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     What a write of a channel without SCIM ids expects of the customer keys it was resolved by. The store checks it
///     inside the write transaction, before the conditions of the write.
/// </summary>
/// <remarks>
///     WHY: The channel resolves its keys before the write starts. A key that moved since would make the write change
///     a resource the record no longer names, and the version of a representation proves nothing about a key the
///     channel may not even read.
/// </remarks>
internal sealed class ScimKeyBinding
{
    private readonly IReadOnlyDictionary<string, ScimIdentitySearchRequest> _views;

    internal ScimKeyBinding(
        IReadOnlyList<ScimKeyExpectation> keys,
        ScimRemovalBasis? removal = null
    ) : this(keys, removal, FrozenDictionary<string, ScimIdentitySearchRequest>.Empty) { }

    private ScimKeyBinding(
        IReadOnlyList<ScimKeyExpectation> keys,
        ScimRemovalBasis? removal,
        IReadOnlyDictionary<string, ScimIdentitySearchRequest> views
    )
    {
        Keys = keys;
        Removal = removal;
        _views = views;
    }

    /// <summary>Gets the keys the write was resolved by.</summary>
    internal IReadOnlyList<ScimKeyExpectation> Keys { get; }

    /// <summary>Gets why a complete run removes or clears the resource, or null for a write of a record.</summary>
    internal ScimRemovalBasis? Removal { get; }

    /// <summary>Returns a copy that searches the keys of each resource type in the given view.</summary>
    /// <param name="views">The search without a filter that the channel is granted now, by resource type name.</param>
    internal ScimKeyBinding WithViews(
        IReadOnlyDictionary<string, ScimIdentitySearchRequest> views
    ) => new(Keys, Removal, views);

    /// <summary>Gets the granted search of a resource type.</summary>
    internal ScimIdentitySearchRequest ViewOf(
        ScimResourceTypeDefinition type
    ) => _views.TryGetValue(type.Name, out var view)
        ? view
        : throw new InvalidOperationException("A key binding reaches the store with its search views.");
}
