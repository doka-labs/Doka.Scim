namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The recorded carriers of one client for the resources of a response, with the key to match them.</summary>
/// <remarks>Dispose the instance when the response is written; disposing erases the key.</remarks>
[PublicAPI]
public sealed class ScimMemberCarriers : IDisposable
{
    private readonly ImmutableDictionary<string, ImmutableDictionary<string, ImmutableArray<string>>> _carriers;
    private readonly byte[] _key;

    /// <summary>Creates the carriers of one response.</summary>
    /// <param name="carriers">The fingerprints per resource identifier and agreed member.</param>
    /// <param name="key">The fingerprint key of the tenant and source; the instance keeps a copy.</param>
    public ScimMemberCarriers(
        IReadOnlyDictionary<string, ImmutableDictionary<string, ImmutableArray<string>>> carriers,
        ReadOnlySpan<byte> key
    )
    {
        ArgumentNullException.ThrowIfNull(carriers);
        _carriers = carriers.ToImmutableDictionary(StringComparer.Ordinal);

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        _key = key.ToArray();
    }

    /// <inheritdoc />
    public void Dispose() => CryptographicOperations.ZeroMemory(_key);

    /// <summary>Gets whether an element of a resource is where the client sent an agreed member.</summary>
    /// <param name="resourceId">The resource identifier.</param>
    /// <param name="member">The agreed member in attribute notation.</param>
    /// <param name="element">The element as the response shows it, without the member.</param>
    public bool IsCarrier(
        string resourceId,
        string member,
        JsonObject element
    ) => _carriers.TryGetValue(resourceId, out var members)
        && members.TryGetValue(member, out var fingerprints)
        && fingerprints.Contains(ScimMemberCarrierWrite.Fingerprint(element, _key));
}
