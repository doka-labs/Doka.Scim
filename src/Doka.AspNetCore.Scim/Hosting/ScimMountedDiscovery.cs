namespace Doka.AspNetCore.Scim.Hosting;

/// <summary>
///     Records which discovery endpoints the entry points mapped, and whether anonymous callers may read them.
/// </summary>
internal sealed class ScimMountedDiscovery
{
    private readonly ConcurrentDictionary<ScimDiscoveryEndpoint, bool> _anonymous = new();

    /// <summary>
    ///     Records a mapped endpoint. An endpoint mapped more than once counts as anonymous when one mapping is.
    /// </summary>
    internal static void Record(
        IServiceProvider services,
        ScimDiscoveryEndpoint endpoint,
        bool allowAnonymous
    ) => services
        .GetService<ScimMountedDiscovery>()
        ?._anonymous
        .AddOrUpdate(endpoint, allowAnonymous, (_, mapped) => mapped || allowAnonymous);

    /// <summary>
    ///     Returns whether anonymous callers may read the endpoint, or null when no entry point mapped it.
    /// </summary>
    internal bool? AllowsAnonymous(
        ScimDiscoveryEndpoint endpoint
    ) => _anonymous.TryGetValue(endpoint, out var anonymous)
        ? anonymous
        : null;
}
