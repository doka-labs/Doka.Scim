namespace Doka.Scim.Protocol.Filters;

/// <summary>Applies an enclosed predicate to one bound element of the target attribute.</summary>
[PublicAPI]
public sealed class ScimValuePathFilter : ScimFilter
{
    internal ScimValuePathFilter(
        ScimFilterPath path,
        ScimFilter predicate
    )
    {
        Path = path;
        Predicate = predicate;
    }

    /// <summary>Gets the attribute whose element is being tested.</summary>
    public ScimFilterPath Path { get; }

    /// <summary>Gets the predicate evaluated within a single element.</summary>
    public ScimFilter Predicate { get; }
}
