namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Decides which methods an item of a resource type or the subject alias allows, without depending on a
///     transport.
/// </summary>
internal static class ScimItemMethods
{
    /// <summary>Resolves the allowed methods and whether the answer announces the accepted patch media types.</summary>
    /// <param name="context">The operation context of the request.</param>
    /// <param name="method">The method of the request as received.</param>
    /// <param name="id">The item id, or null for the subject alias.</param>
    /// <param name="cancellationToken">Cancels the resolution.</param>
    internal static async Task<(string Allow, bool AcceptsPatch)> ResolveAsync(
        ScimOperationContext context,
        string method,
        string? id,
        CancellationToken cancellationToken
    )
    {
        var services = context.Services;
        var resolver = ScimChannelDiscoveryResolver.Find(services, context.ChannelId, context.Input);
        var discovery = resolver is null
            ? null
            : await resolver
                .ResolveAsync(context.Caller, ScimDiscoveryEndpoint.ServiceProviderConfig, cancellationToken)
                .ConfigureAwait(false);

        if (discovery is not null)
        {
            ScimAccessEvidence.Bind(context, discovery.TenantId, discovery.SourceId);
        }

        var capabilities = discovery?.Capabilities;
        var alias = id is null;
        var post = alias;
        var aliasUnavailable = alias
            && (capabilities?.Me == false
                || !services
                    .GetRequiredService<IServiceProviderIsService>()
                    .IsService(typeof(IScimMeResolver)));

        var patch = capabilities?.Patch != false;
        var allow = (aliasUnavailable, post, patch) switch
        {
            (true, _, _) => ScimHttpMethods.Options,
            (_, true, true) => "GET, HEAD, POST, PUT, PATCH, DELETE, OPTIONS",
            (_, true, false) => "GET, HEAD, POST, PUT, DELETE, OPTIONS",
            (_, false, true) => "GET, HEAD, PUT, PATCH, DELETE, OPTIONS",
            (_, false, false) => "GET, HEAD, PUT, DELETE, OPTIONS",
        };

        return (allow, method == ScimHttpMethods.Options && !aliasUnavailable && patch);
    }
}
