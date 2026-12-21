namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Selection from the installed service policies. For single mode the policy can resolve ambiguity before
///     returning the selected binding.
/// </summary>
[PublicAPI]
public sealed record ScimEndpointSelection(
    string Revision,
    IReadOnlyList<ScimEndpointGrant> Members
)
{
    /// <summary>Explicitly aggregate all selected bindings. Every selected member must authenticate.</summary>
    public bool Aggregate { get; init; }

    /// <summary>
    ///     Optional serve-stale interval measured from original PTR expiry. Its null default admits only proven fresh
    ///     PTR
    ///     data.
    /// </summary>
    public TimeSpan? MaximumPtrStaleness { get; init; }
}
