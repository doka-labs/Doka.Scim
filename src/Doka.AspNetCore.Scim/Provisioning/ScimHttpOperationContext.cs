namespace Doka.AspNetCore.Scim.Provisioning;

internal static class ScimHttpOperationContext
{
    /// <summary>Gets the operation context of the request, created on first use and kept for the request.</summary>
    /// <remarks>
    ///     WHY: The steps of one request, including every Bulk operation, pass results through one item store.
    /// </remarks>
    internal static ScimOperationContext For(
        HttpContext http
    )
    {
        if (http.Features.Get<ScimOperationContext>() is { } existing)
        {
            return existing;
        }

        var context = new ScimOperationContext(http.User, http.RequestServices, http.Request.Method.ToUpperInvariant())
        {
            Catalog = http
                .GetEndpoint()
                ?.Metadata
                .GetMetadata<ScimResourceCatalog>(),
        };

        // WHY: Host policies that the core calls with the operation context, such as the search rate weight, read the
        // request they run for through it.
        context.Set(http);
        http.Features.Set(context);

        return context;
    }
}
