namespace Doka.AspNetCore.Scim.Provisioning;

/// <summary>Maps authenticated resource and search operations in the host's SCIM route group.</summary>
[PublicAPI]
public static class ScimIdentityEndpoints
{
    // WHY: The mapping entry points stay classic extension methods. An extension block adds a public
    // compiler-generated marker type whose marker method takes the receiver as its first parameter, so reflection
    // over the public mapping methods of the assembly would report it as one more entry point.

    /// <summary>Maps standard resources and any additional types provisioned by this host.</summary>
    public static void MapScimIdentities(
        this IEndpointRouteBuilder endpoints,
        int maxBodyBytes = 10 * 1024 * 1024,
        IEnumerable<ScimResourceTypeDefinition>? resourceTypes = null
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ScimHostAuthentication.Require(endpoints.ServiceProvider, nameof(MapScimIdentities));
        ScimHostOptions.Require(endpoints.ServiceProvider, nameof(MapScimIdentities));
        new ScimHostPrerequisites(endpoints, nameof(MapScimIdentities))
            .ResourceStore()
            .ProvisioningAccess()
            .ClientAgreements()
            .AsyncResults();

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBodyBytes);
        var types = resourceTypes?.ToArray()
            ??
            [
                ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group,
                ScimDeviceResourceTypes.Device, ScimDeviceResourceTypes.EndpointApp,
            ];

        var identities = ScimAccessAudit
            .ForEndpoints(endpoints)
            .WithMetadata(new ScimResourceCatalog(types), new ScimBodyLimit(maxBodyBytes));

        foreach (var type in types)
        {
            var routes = ScimRequestPath
                .MapCollection(identities, type.Endpoint)
                .DisableCookieRedirect();

            routes.Map(
                "/{id}",
                (HttpContext http, string id) => http.Request.Method switch
                {
                    ScimHttpMethods.Get
                        or ScimHttpMethods.Head
                        or ScimHttpMethods.Put
                        or ScimHttpMethods.Patch
                        or ScimHttpMethods.Delete => HandleAsync(http, type, id, maxBodyBytes),
                    _ => WriteItemMethodsAsync(http, id),
                });

            routes
                .Map(
                    "",
                    http => http.Request.Method switch
                    {
                        ScimHttpMethods.Get or ScimHttpMethods.Head => ScimSearchEndpoints.HandleCollectionAsync(
                            http,
                            type,
                            maxBodyBytes),
                        ScimHttpMethods.Post => HandleAsync(http, type, null, maxBodyBytes),
                        _ => ScimMethodResponse.WriteAsync(http, "GET, HEAD, POST, OPTIONS"),
                    })
                .WithMetadata(ScimAuditRoute.Collection);
        }

        identities
            .Map(
                "/Me",
                http => http.Request.Method switch
                {
                    ScimHttpMethods.Get
                        or ScimHttpMethods.Head
                        or ScimHttpMethods.Post
                        or ScimHttpMethods.Put
                        or ScimHttpMethods.Patch
                        or ScimHttpMethods.Delete => HandleAsync(http, null, null, maxBodyBytes, types),
                    _ => WriteItemMethodsAsync(http, null),
                })
            .DisableCookieRedirect();

        ScimSearchEndpoints.MapResourceSearch(identities, types, maxBodyBytes);
    }

    private static async Task WriteItemMethodsAsync(
        HttpContext http,
        string? id
    )
    {
        if (!await ScimMethodResponse
            .ChallengeUnlessAuthenticatedAsync(http)
            .ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var (allow, acceptsPatch) = await ScimItemMethods
                .ResolveAsync(ScimHttpOperationContext.For(http), http.Request.Method, id, http.RequestAborted)
                .ConfigureAwait(false);

            if (acceptsPatch)
            {
                http.Response.Headers[ScimHttpHeaders.AcceptPatch] = ScimIdentityBody.SupportedMediaTypes;
            }

            await ScimMethodResponse
                .WriteMethodAsync(http, allow)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (!http.Response.HasStarted)
        {
            await ScimHttpResponse
                .ErrorAsync(http, error.Status, error.Message, error.ScimType)
                .ConfigureAwait(false);
        }
    }

    private static async Task HandleAsync(
        HttpContext http,
        ScimResourceTypeDefinition? type,
        string? id,
        int maxBodyBytes,
        ScimResourceTypeDefinition[]? aliasTypes = null
    )
    {
        if (!await ScimMethodResponse
            .ChallengeUnlessAuthenticatedAsync(http)
            .ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (id is not null)
            {
                id = ScimRequestPath.ResolveItem(http, id);
            }

            await ScimProvisioningDispatcher
                .DispatchAsync(http, type, id, maxBodyBytes, aliasTypes, http.RequestAborted)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (!http.Response.HasStarted)
        {
            if (aliasTypes is not null
                && error.Status == StatusCodes.Status404NotFound)
            {
                http.Response.Headers.Remove(ScimHttpHeaders.Location);
            }
            else if (aliasTypes is not null
                && !error.LocationWithheld
                && error.Status != StatusCodes.Status401Unauthorized)
            {
                ScimSubjectLocation.Restore(http);
            }

            await ScimHttpResponse
                .ErrorAsync(http, error.Status, error.Message, error.ScimType)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (ScimHttpResponse.CanReportDatabaseFailure(http, error))
        {
            ScimSubjectLocation.Restore(http);
            await ScimHttpResponse
                .ErrorAsync(
                    http,
                    ScimHttpStatusCodes.InternalServerError,
                    "The resource operation could not be confirmed.")
                .ConfigureAwait(false);
        }
    }
}
