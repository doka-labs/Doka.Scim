namespace Doka.Scim.Protocol.Provisioning;

/// <summary>The keys a file lists, compared as the key search compares them.</summary>
internal sealed class ScimListedKeys
{
    private readonly ScimChannelKey _key;
    private readonly IReadOnlyCollection<string> _values;
    private HashSet<string>? _compared;

    internal ScimListedKeys(
        ScimChannelKey key,
        IReadOnlyCollection<string> values
    )
    {
        _key = key;
        _values = values;
    }

    internal bool Contains(
        string value,
        IScimUserNamePreparation names
    )
    {
        // WHY: A run checks many resources against the same keys, so their comparison keys are formed once.
        _compared ??= _values
            .Select(listed => _key.ComparisonKey(listed, names))
            .ToHashSet(StringComparer.Ordinal);

        return _compared.Contains(_key.ComparisonKey(value, names));
    }
}
