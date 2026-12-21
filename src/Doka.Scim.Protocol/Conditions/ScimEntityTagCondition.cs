namespace Doka.Scim.Protocol.Conditions;

/// <summary>An immutable entity-tag condition for an HTTP header or a Bulk operation.</summary>
[PublicAPI]
public sealed class ScimEntityTagCondition
{
    private readonly ImmutableArray<string> _tags;
    private readonly bool _wildcard;

    private ScimEntityTagCondition(
        ImmutableArray<string> tags,
        bool wildcard = false
    )
    {
        _tags = tags;
        _wildcard = wildcard;
    }

    internal bool IsWildcard => _wildcard;

    /// <summary>Reads all field lines as one RFC 9110 HTTP list. The header must be present.</summary>
    public static ScimEntityTagCondition ParseHeader(
        IEnumerable<string?> fieldLines
    )
    {
        ArgumentNullException.ThrowIfNull(fieldLines);
        var field = string.Join(",", fieldLines);
        var value = field
            .AsSpan()
            .Trim(" \t");

        if (value is "*")
        {
            return new ScimEntityTagCondition([], true);
        }

        var tags = ImmutableArray.CreateBuilder<string>();
        var index = 0;
        while (index < value.Length)
        {
            if (value[index] is ' ' or '\t' or ',')
            {
                index++;
                continue;
            }

            var start = index;
            if (!ReadTag(value, ref index))
            {
                throw Invalid();
            }

            tags.Add(
                value[start..index]
                    .ToString());

            while (index < value.Length
                && value[index] is ' ' or '\t')
            {
                index++;
            }

            if (index < value.Length
                && value[index++] != ',')
            {
                throw Invalid();
            }
        }

        return new ScimEntityTagCondition(tags.ToImmutable());
    }

    /// <summary>Reads the optional single decoded Operations[].version value for a Bulk operation.</summary>
    public static ScimEntityTagCondition? ParseBulk(
        string method,
        JsonElement version
    )
    {
        ArgumentNullException.ThrowIfNull(method);
        if (version.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        if (method is not (ScimHttpMethods.Put or ScimHttpMethods.Patch or ScimHttpMethods.Delete)
            || version.ValueKind != JsonValueKind.String)
        {
            throw Invalid();
        }

        var tag = version.GetRequiredString();
        var index = 0;
        if (!ReadTag(tag, ref index)
            || index != tag.Length)
        {
            throw Invalid();
        }

        return new ScimEntityTagCondition([tag]);
    }

    /// <summary>Evaluates an If-Match or a Bulk version against the current selected representation.</summary>
    public bool MatchesStrong(
        bool exists,
        string? currentTag
    ) => Matches(exists, currentTag, true);

    /// <summary>Tests whether an If-None-Match value includes the current selected representation.</summary>
    public bool MatchesWeak(
        bool exists,
        string? currentTag
    ) => Matches(exists, currentTag, false);

    private bool Matches(
        bool exists,
        string? currentTag,
        bool strong
    )
    {
        if (!exists
            || _wildcard
            || currentTag is null)
        {
            return exists && _wildcard;
        }

        var index = 0;
        if (!ReadTag(currentTag, ref index)
            || index != currentTag.Length)
        {
            throw new ArgumentException("Selected representation has an invalid entity tag.", nameof(currentTag));
        }

        if (strong && currentTag.StartsWith("W/", StringComparison.Ordinal))
        {
            return false;
        }

        var opaque = currentTag.AsSpan(
            currentTag[0] == 'W'
                ? 2
                : 0);

        foreach (var tag in _tags)
        {
            var weak = tag[0] == 'W';
            if ((!strong || !weak)
                && tag
                    .AsSpan(
                        weak
                            ? 2
                            : 0)
                    .SequenceEqual(opaque))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ReadTag(
        ReadOnlySpan<char> value,
        ref int index
    )
    {
        if (value[index..]
            .StartsWith("W/", StringComparison.Ordinal))
        {
            index += 2;
        }

        if (index == value.Length
            || value[index++] != '"')
        {
            return false;
        }

        while (index < value.Length)
        {
            var character = value[index++];
            if (character == '"')
            {
                return true;
            }

            if (character < 0x21
                || character == 0x7f
                || character > 0xff)
            {
                return false;
            }
        }

        return false;
    }

    private static ScimProtocolException Invalid() => new(
        ScimHttpStatusCodes.BadRequest,
        null,
        "Invalid entity tag condition.");
}
