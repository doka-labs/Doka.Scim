namespace Doka.Scim.Protocol.Async;

/// <summary>
///     Lists the resource catalog of every endpoint the channel serves at a route for a method, in endpoint order;
///     an entry is null for an endpoint that mounts no catalog, and the list is empty when the route is gone.
/// </summary>
/// <param name="services">The services of the work scope.</param>
/// <param name="route">The route pattern the request was accepted at.</param>
/// <param name="method">The upper-case method the route served the request with.</param>
internal delegate ScimResourceCatalog?[] ScimAsyncRouteCatalogs(
    IServiceProvider services,
    string route,
    string method
);
