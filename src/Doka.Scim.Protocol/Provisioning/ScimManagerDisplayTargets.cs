namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Trusted User targets whose displayName may participate in manager searches in one tenant and source.
/// </summary>
[PublicAPI]
public sealed class ScimManagerDisplayTargets
{
    /// <summary>Supplies the complete effective target read grant. Null permits every User in this inventory.</summary>
    /// <remarks>An empty set permits none. Include only targets for which the caller may read the resource,
    /// its identity and its displayName. The grant must track the same policy as individual target reads.</remarks>
    public ScimManagerDisplayTargets(
        IEnumerable<string>? allowedIds
    )
    {
        AllowedIds = allowedIds?.ToFrozenSet(StringComparer.Ordinal);
        if (AllowedIds?.Any(string.IsNullOrEmpty) == true)
        {
            throw new ArgumentException("Expected opaque nonempty resource IDs.", nameof(allowedIds));
        }

        Revision = AllowedIds is null
            ? "all"
            : Convert.ToHexString(
                SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(AllowedIds.Order(StringComparer.Ordinal))));
    }

    /// <summary>Gets the authorized IDs in this inventory, or null for a full inventory grant.</summary>
    public IReadOnlySet<string>? AllowedIds { get; }

    internal string Revision { get; }
}
