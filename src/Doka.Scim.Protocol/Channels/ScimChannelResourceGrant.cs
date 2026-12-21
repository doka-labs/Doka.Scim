namespace Doka.Scim.Protocol.Channels;

/// <summary>Lists the field paths a channel may read and write on one resource type.</summary>
/// <remarks>
///     A path is an attribute path such as <c>name.givenName</c>, a path qualified with the schema URI for extension
///     and custom schema attributes, or a grant per type value such as <c>emails[type eq "external"]</c>. A field
///     that no path lists does not exist for the channel. Writing without reading is allowed. A field that several
///     channels of a tenant write needs a rank from each of them; the higher rank keeps the value and the last writer
///     wins within one rank.
/// </remarks>
[PublicAPI]
public sealed class ScimChannelResourceGrant
{
    /// <summary>Declares the readable and writable field paths of one resource type.</summary>
    /// <param name="resourceType">The name of the resource type in the catalog.</param>
    /// <param name="read">The field paths the channel may read.</param>
    /// <param name="write">The field paths the channel may write.</param>
    /// <param name="ranks">The rank of write paths, keyed by a path of <paramref name="write" />.</param>
    /// <exception cref="ArgumentException">A ranked path is not a write path.</exception>
    public ScimChannelResourceGrant(
        string resourceType,
        IEnumerable<string>? read = null,
        IEnumerable<string>? write = null,
        IReadOnlyDictionary<string, int>? ranks = null
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(resourceType);
        ResourceType = resourceType;
        Read = Paths(read, nameof(read));
        Write = Paths(write, nameof(write));
        Ranks = ranks?.ToImmutableDictionary(StringComparer.Ordinal) ?? ImmutableDictionary<string, int>.Empty;
        foreach (var path in Ranks.Keys)
        {
            if (!Write.Contains(path, StringComparer.Ordinal))
            {
                throw new ArgumentException($"The ranked path '{path}' is not a write path.", nameof(ranks));
            }
        }
    }

    /// <summary>Gets the name of the resource type in the catalog.</summary>
    public string ResourceType { get; }

    /// <summary>Gets the field paths the channel may read.</summary>
    public ImmutableArray<string> Read { get; }

    /// <summary>Gets the field paths the channel may write.</summary>
    public ImmutableArray<string> Write { get; }

    /// <summary>Gets the rank of write paths; a higher rank keeps a field that several channels write.</summary>
    public ImmutableDictionary<string, int> Ranks { get; }

    private static ImmutableArray<string> Paths(
        IEnumerable<string>? paths,
        string parameterName
    )
    {
        var result = paths?.ToImmutableArray() ?? [];
        foreach (var path in result)
        {
            ArgumentException.ThrowIfNullOrEmpty(path, parameterName);
        }

        return result;
    }
}
