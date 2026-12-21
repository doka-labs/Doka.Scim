namespace Doka.Scim;

internal sealed class ScimAttributeScope
{
    internal static readonly ScimAttributeScope Empty = new([], false);

    private readonly FrozenDictionary<string, ScimAttributeDefinition> _attributes;
    private readonly ScimAttributeNameRegistry _names;

    internal ScimAttributeScope(
        IEnumerable<ScimAttributeDefinition> definitions,
        bool allowReferenceSubAttribute
    )
    {
        ArgumentNullException.ThrowIfNull(definitions);
        Values = [.. definitions];
        var names = new List<string>(Values.Length);
        var definesReference = false;
        foreach (var attribute in Values)
        {
            ArgumentNullException.ThrowIfNull(attribute);
            if (attribute is { Type: ScimAttributeType.Reference, ReferenceTypes.IsEmpty: true })
            {
                throw new ArgumentException(
                    $"Reference attribute '{attribute.Name}' requires at least one declared target type.",
                    nameof(definitions));
            }

            if (attribute.Name == ScimAttributeNames.Ref)
            {
                if (!allowReferenceSubAttribute || definesReference)
                {
                    throw new ArgumentException(
                        "Expected a single reference sub-attribute in a complex scope.",
                        nameof(definitions));
                }

                definesReference = true;
            }
            else
            {
                names.Add(attribute.Name);
            }
        }

        _names = new ScimAttributeNameRegistry(names, definesReference);
        _attributes = Values.ToFrozenDictionary(attribute => attribute.Name, StringComparer.Ordinal);
    }

    internal ImmutableArray<ScimAttributeDefinition> Values { get; }

    internal bool TryGet(
        string? name,
        [NotNullWhen(true)] out ScimAttributeDefinition? attribute
    )
    {
        if (_names.TryResolve(name, out var canonicalName))
        {
            attribute = _attributes[canonicalName];
            return true;
        }

        attribute = null;

        return false;
    }
}
