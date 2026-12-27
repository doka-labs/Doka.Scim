namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Why a complete run removes or clears a resource: its key is none of the keys the file lists. A removal also
///     requires that nobody else changed the resource since the plan.
/// </summary>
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
        ScimPlannedRevision? revision,
        ScimListedKeys? listed
    )
    {
        _type = type;
        _key = key;
        _planned = planned;
        Revision = revision;
        _listed = listed;
    }

    /// <summary>
    ///     Gets the revision from which only the run itself may have changed the resource, or null when any change is
    ///     allowed.
    /// </summary>
    internal ScimPlannedRevision? Revision { get; }

    /// <summary>
    ///     The resource still has the key it was planned with, which may be none, and only the run changed it since.
    /// </summary>
    internal static ScimRemovalBasis Unchanged(
        ScimResourceTypeDefinition type,
        ScimChannelKey key,
        string? planned,
        ScimPlannedRevision revision
    ) => new(type, key, planned, revision, null);

    /// <summary>The file lists no key that selects the resource, whatever key the resource has now.</summary>
    internal static ScimRemovalBasis Unlisted(
        ScimResourceTypeDefinition type,
        ScimChannelKey key,
        ScimListedKeys listed
    ) => new(type, key, null, null, listed);

    /// <summary>Gets whether the stored resource is still selected for its removal or clearing.</summary>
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
