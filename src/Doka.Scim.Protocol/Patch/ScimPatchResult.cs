namespace Doka.Scim.Protocol.Patch;

/// <summary>A detached resource draft and the protected input to process in the same write transaction.</summary>
[PublicAPI]
public sealed class ScimPatchResult
{
    private readonly ImmutableArray<ScimWriteOnlyInput> _protected;

    private readonly Dictionary<string, string>? _survivingParents;

    internal ScimPatchResult(
        JsonElement resource,
        bool changed,
        ImmutableArray<ScimWriteOnlyInput> protectedInputs,
        Dictionary<string, string>? survivingParents
    )
    {
        Resource = resource;
        Changed = changed;
        _protected = protectedInputs;
        _survivingParents = survivingParents;
    }

    /// <summary>Gets the complete updated resource for the write processor, before response projection.</summary>
    [JsonIgnore]
    public JsonElement Resource { get; }

    /// <summary>Gets the fields the operations sent.</summary>
    internal ScimPatchTargets Sent { get; init; } = new();

    /// <summary>Gets the fields from which the operations removed a value.</summary>
    internal ScimPatchTargets Removed { get; init; } = new();

    /// <summary>Gets whether ordinary resource data differs or credential work requires a write decision.</summary>
    public bool Changed { get; }

    /// <summary>
    ///     Locates a previously assigned private field after list edits. Returns null when its owning object was
    ///     removed.
    /// </summary>
    public string? GetRetainedPath(
        string originalPath
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(originalPath);
        var split = originalPath.LastIndexOf('/');
        ArgumentOutOfRangeException.ThrowIfNegative(split);
        if (_survivingParents is null)
        {
            return originalPath;
        }

        return _survivingParents.TryGetValue(originalPath[..split], out var owner)
            ? owner + originalPath[split..]
            : null;
    }

    internal string? RetainedOwner(
        string previous
    ) => _survivingParents is null
        ? previous
        : _survivingParents.GetValueOrDefault(previous);

    internal void BindRetainedOwners(
        string pointer,
        ScimAttributeDefinition field,
        JsonElement[] previous,
        JsonElement[] current,
        int?[] matches,
        ScimFilterEvaluator evaluator
    )
    {
        if (_survivingParents is null)
        {
            return;
        }

        field.TryGetSubAttribute(ScimAttributeNames.Type, out var type);
        field.TryGetSubAttribute(ScimAttributeNames.Value, out var value);
        var prefix = pointer + "/";
        Dictionary<int, int> pinned = [];
        HashSet<int> claimed = [];
        for (var i = 0; i < previous.Length; i++)
        {
            if (_survivingParents.TryGetValue(prefix + i.ToString(CultureInfo.InvariantCulture), out var path)
                && path.StartsWith(prefix, StringComparison.Ordinal)
                && ScimJsonInput.TryParseArrayIndex(path.AsSpan(prefix.Length), out var index)
                && index < current.Length
                && SameKey(type, previous[i], current[index])
                && SameKey(value, previous[i], current[index]))
            {
                pinned.Add(index, i);
                claimed.Add(i);
            }
        }

        for (var i = 0; i < matches.Length; i++)
        {
            if (pinned.TryGetValue(i, out var original))
            {
                matches[i] = original;
            }
            else if (matches[i] is { } source
                && claimed.Contains(source))
            {
                matches[i] = null;
            }
        }

        bool SameKey(
            ScimAttributeDefinition? key,
            JsonElement left,
            JsonElement right
        )
        {
            if (key is null)
            {
                return true;
            }

            left.TryGetProperty(key.Name, out var a);
            right.TryGetProperty(key.Name, out var b);

            return evaluator.SameInputElement(key, a, b);
        }
    }

    /// <summary>Returns the ordered write-only changes to the credential processor.</summary>
    public ImmutableArray<ScimWriteOnlyInput> GetWriteOnlyValues() => _protected;
}
