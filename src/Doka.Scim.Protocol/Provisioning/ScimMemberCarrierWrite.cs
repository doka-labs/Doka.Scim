namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     What one write of a client whose member agreement mirrors responses asks the store to do in the same
///     transaction: keep the sub-attributes of agreed elements the client cannot see, and record where the client
///     sent its members.
/// </summary>
/// <remarks>
///     WHY: The client sees its members instead of the agreed elements. A replacement it sends therefore lacks
///     those elements, and only the stored state tells where the members belong in its next response.
/// </remarks>
[PublicAPI]
public sealed class ScimMemberCarrierWrite
{
    /// <summary>Creates the request of one write.</summary>
    /// <param name="clientId">The client whose responses mirror its members.</param>
    /// <param name="locators">The members whose carriers this write sets.</param>
    /// <param name="elements">The agreed elements of the client's agreement.</param>
    /// <param name="members">Every member the client's agreement names, also those this write does not set.</param>
    /// <param name="preserveElements">Whether the write replaces lists that hold agreed elements.</param>
    public ScimMemberCarrierWrite(
        string clientId,
        IEnumerable<ScimMemberCarrierLocator> locators,
        IEnumerable<ScimAgreedElement> elements,
        IEnumerable<string> members,
        bool preserveElements
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(locators);
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(members);
        ClientId = clientId;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        Locators = locators.ToImmutableArray();

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        Elements = elements.ToImmutableArray();
        Members = members.ToImmutableArray();
        PreserveElements = preserveElements;
    }

    // WHY: A write accepted for asynchronous execution stores its request; this constructor restores it.
    [JsonConstructor]
    internal ScimMemberCarrierWrite(
        string clientId,
        ImmutableArray<ScimMemberCarrierLocator> locators,
        ImmutableArray<ScimAgreedElement> elements,
        ImmutableArray<string> members,
        bool preserveElements
    ) : this(clientId, (IEnumerable<ScimMemberCarrierLocator>)locators, elements, members, preserveElements) { }

    /// <summary>Gets the client whose responses mirror its members.</summary>
    public string ClientId { get; }

    /// <summary>Gets the members whose carriers this write sets.</summary>
    public ImmutableArray<ScimMemberCarrierLocator> Locators { get; }

    /// <summary>Gets the agreed elements of the client's agreement.</summary>
    public ImmutableArray<ScimAgreedElement> Elements { get; }

    /// <summary>
    ///     Gets every member the client's agreement names. A store removes the recorded carriers of any other member
    ///     of this client with the write.
    /// </summary>
    public ImmutableArray<string> Members { get; }

    /// <summary>Gets whether the write replaces lists that hold agreed elements.</summary>
    public bool PreserveElements { get; }

    /// <summary>
    ///     Keeps in a replacement what the client could not see: the sub-attributes of each agreed element other than
    ///     the receiving one, and an agreed element whose member the client removed while other values remain.
    /// </summary>
    /// <remarks>
    ///     A <c>primary</c> value is kept only while no other element of the list claims it, because a client may
    ///     name its own primary element.
    /// </remarks>
    /// <param name="previous">The stored resource before the write.</param>
    /// <param name="desired">The resource the write produces; changed in place.</param>
    /// <returns>Whether anything was kept.</returns>
    public bool Preserve(
        JsonObject previous,
        JsonObject desired
    )
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(desired);
        var kept = false;
        if (!PreserveElements)
        {
            return kept;
        }

        foreach (var element in Elements)
        {
            if (List(previous, element.Schema, element.Attribute) is not { } before)
            {
                continue;
            }

            var hidden = before
                .OfType<JsonObject>()
                .Where(item => Identifies(item, element.FixedValues))
                .ToArray();

            if (hidden.Length == 0)
            {
                continue;
            }

            var after = List(desired, element.Schema, element.Attribute) ?? Attach(desired, element);
            var claimed = after
                .OfType<JsonObject>()
                .Any(item => !Identifies(item, element.FixedValues) && IsPrimary(item));

            var sent = after
                .OfType<JsonObject>()
                .FirstOrDefault(item => Identifies(item, element.FixedValues));

            for (var index = 0; index < hidden.Length; index++)
            {
                var restored = (JsonObject)hidden[index]
                    .DeepClone();

                if (claimed)
                {
                    Remove(restored, ScimAttributeNames.Primary);
                }

                if (index == 0
                    && sent is not null)
                {
                    foreach (var (name, value) in restored.ToArray())
                    {
                        if (Key(sent, name) is null)
                        {
                            sent[name] = value?.DeepClone();
                            kept = true;
                        }
                    }

                    continue;
                }

                if (index == 0)
                {
                    Remove(restored, element.Receiver);
                }

                if (restored.Any(item => Key(element.FixedValues, item.Key) is null))
                {
                    after.Add(restored);
                    kept = true;
                }
            }

            if (after.Count == 0)
            {
                Detach(desired, element);
            }
        }

        return kept;
    }

    /// <summary>
    ///     Gets the keyed fingerprints of the elements that carry each located member in the resource a write
    ///     produced. A member whose carrier is no longer present maps to an empty list.
    /// </summary>
    /// <remarks>
    ///     A member without a carrier keeps its recorded fingerprints while none of them matches an element any
    ///     more: both mean that the member has no carrier, so the record does not change.
    /// </remarks>
    /// <param name="desired">The resource the write produces.</param>
    /// <param name="key">The fingerprint key of the tenant and source.</param>
    /// <param name="recorded">The fingerprints recorded before the write, per agreed member.</param>
    public ImmutableDictionary<string, ImmutableArray<string>> Fingerprints(
        JsonObject desired,
        ReadOnlySpan<byte> key,
        IReadOnlyDictionary<string, ImmutableArray<string>> recorded
    )
    {
        ArgumentNullException.ThrowIfNull(desired);
        ArgumentNullException.ThrowIfNull(recorded);
        var result = ImmutableDictionary.CreateBuilder<string, ImmutableArray<string>>(StringComparer.Ordinal);
        foreach (var locator in Locators)
        {
            var items = List(desired, locator.Schema, locator.Attribute)
                    ?.OfType<JsonObject>()
                    .ToArray()
                ?? [];

            var carriers = ImmutableArray.CreateBuilder<string>();
            var present = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                var fingerprint = Fingerprint(item, key);
                present.Add(fingerprint);
                if ((locator.Template is { } template && Canonical(template) == Canonical(item))
                    || (locator.Selector is { } selector && Identifies(item, selector)))
                {
                    carriers.Add(fingerprint);
                }
            }

            result[locator.Member] = carriers.Count == 0
                && recorded.TryGetValue(locator.Member, out var before)
                && !before.Any(present.Contains)
                    ? before
                    : carriers.ToImmutable();
        }

        return result.ToImmutable();
    }

    /// <summary>Computes the keyed fingerprint of an element, independent of member order and name case.</summary>
    /// <param name="element">The element without the agreed member.</param>
    /// <param name="key">The fingerprint key of the tenant and source.</param>
    public static string Fingerprint(
        JsonObject element,
        ReadOnlySpan<byte> key
    )
    {
        ArgumentNullException.ThrowIfNull(element);

        return Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(Canonical(element))));
    }

    private static string Canonical(
        JsonObject element
    ) => new JsonArray(
        element
            .Where(item => item.Value is not null && item.Value.GetValueKind() != JsonValueKind.Null)
            .OrderBy(item => item.Key.ToUpperInvariant(), StringComparer.Ordinal)
            .Select(item => (JsonNode)new JsonArray(item.Key.ToUpperInvariant(), item.Value?.DeepClone()))
            .ToArray()).ToJsonString();

    private static bool Identifies(
        JsonObject item,
        ImmutableDictionary<string, string> values
    ) => values.All(value => Key(item, value.Key) is { } name
        && item[name] is JsonValue candidate
        && candidate.TryGetValue<string>(out var text)
        && string.Equals(text, value.Value, StringComparison.OrdinalIgnoreCase));

    private static bool IsPrimary(
        JsonObject item
    ) => Key(item, ScimAttributeNames.Primary) is { } name
        && item[name] is JsonValue value
        && value.TryGetValue<bool>(out var primary)
        && primary;

    private static JsonArray? List(
        JsonObject resource,
        string? schema,
        string attribute
    ) => (schema is null
            ? resource
            : Key(resource, schema) is { } extension
                ? resource[extension] as JsonObject
                : null) is { } owner
        && Key(owner, attribute) is { } name
            ? owner[name] as JsonArray
            : null;

    private static JsonArray Attach(
        JsonObject resource,
        ScimAgreedElement element
    )
    {
        var owner = resource;
        if (element.Schema is { } schema)
        {
            if ((Key(resource, schema) is { } existing
                    ? resource[existing]
                    : null) is not JsonObject extension)
            {
                extension = [];
                resource[Key(resource, schema) ?? schema] = extension;
            }

            owner = extension;
        }

        var list = new JsonArray();
        owner[Key(owner, element.Attribute) ?? element.Attribute] = list;

        return list;
    }

    private static void Detach(
        JsonObject resource,
        ScimAgreedElement element
    )
    {
        var owner = element.Schema is { } schema
            ? (Key(resource, schema) is { } extension
                ? resource[extension]
                : null) as JsonObject
            : resource;

        if (owner is null)
        {
            return;
        }

        Remove(owner, element.Attribute);
        if (element.Schema is { } extensionSchema
            && owner.Count == 0)
        {
            Remove(resource, extensionSchema);
        }
    }

    private static void Remove(
        JsonObject owner,
        string name
    )
    {
        if (Key(owner, name) is { } key)
        {
            owner.Remove(key);
        }
    }

    private static string? Key(
        JsonObject owner,
        string name
    ) => owner
        .Select(item => item.Key)
        .FirstOrDefault(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase));

    private static string? Key(
        ImmutableDictionary<string, string> values,
        string name
    ) => values.Keys.FirstOrDefault(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase));
}
