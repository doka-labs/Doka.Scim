namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Why a complete run removes or clears a resource: its key is none of the keys the file lists.</summary>
/// <remarks>
///     WHY: No revision answers this question. The revision of a resource also advances through writes of its groups,
///     including those of the same run, so the store compares the facts that selected the resource.
/// </remarks>
internal sealed class ScimRemovalBasis
{
    private readonly ScimChannelKey _key;
    private readonly ScimListedKeys? _listed;
    private readonly string? _planned;
    private readonly ScimResourceTypeDefinition _type;

    private ScimRemovalBasis(
        ScimResourceTypeDefinition type,
        ScimChannelKey key,
        string? planned,
        ScimListedKeys? listed
    )
    {
        _type = type;
        _key = key;
        _planned = planned;
        _listed = listed;
    }

    /// <summary>The resource still has the key it was planned with, which may be none.</summary>
    internal static ScimRemovalBasis Unchanged(
        ScimResourceTypeDefinition type,
        ScimChannelKey key,
        string? planned
    ) => new(type, key, planned, null);

    /// <summary>The file lists no key that selects the resource, whatever key the resource has now.</summary>
    internal static ScimRemovalBasis Unlisted(
        ScimResourceTypeDefinition type,
        ScimChannelKey key,
        ScimListedKeys listed
    ) => new(type, key, null, listed);

    /// <summary>Gets whether the stored resource is still one to remove or to clear.</summary>
    internal bool Holds(
        JsonElement stored,
        IScimUserNamePreparation names
    )
    {
        var resource = JsonObject.Create(stored)
            ?? throw new InvalidOperationException("A stored resource is a JSON object.");

        var current = _key.Read(resource, _type);

        return _listed is null
            ? string.Equals(current, _planned, StringComparison.Ordinal)
            : current is null || !_listed.Contains(current, names);
    }
}
