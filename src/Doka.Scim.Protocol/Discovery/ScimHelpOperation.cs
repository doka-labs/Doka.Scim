namespace Doka.Scim.Protocol.Discovery;

/// <summary>Runs one read of the generated help page without depending on a transport.</summary>
/// <remarks>
///     WHY: The page reads the discovery documents through the same operation as the discovery endpoints, so it shows
///     exactly what the caller's discovery shows and cannot drift from it.
/// </remarks>
internal static class ScimHelpOperation
{
    /// <summary>The path of the page below the service root.</summary>
    /// <remarks>
    ///     WHY: Resource type routes may not overlap the reserved service configuration route, so no resource route
    ///     can take this path, whatever endpoints the host registers.
    /// </remarks>
    internal const string Path = "ServiceProviderConfig/help";

    /// <summary>Runs the read of the request.</summary>
    internal static async Task<ScimHelpOutcome> ExecuteAsync(
        ScimOperationContext context,
        ScimHelpRequest request,
        CancellationToken cancellationToken
    )
    {
        if (request.Method is not (ScimHttpMethods.Get or ScimHttpMethods.Head))
        {
            return await MethodsAsync(context, request, cancellationToken)
                .ConfigureAwait(false);
        }

        var schemas = request.ReadsSchemas
            ? await ReadAsync(context, request, ScimDiscoveryEndpoint.Schemas, cancellationToken)
                .ConfigureAwait(false)
            : null;

        var types = request.ReadsResourceTypes
            ? await ReadAsync(context, request, ScimDiscoveryEndpoint.ResourceTypes, cancellationToken)
                .ConfigureAwait(false)
            : null;

        var configuration = await ReadAsync(
                context,
                request,
                ScimDiscoveryEndpoint.ServiceProviderConfig,
                cancellationToken)
            .ConfigureAwait(false);

        if (schemas is null
            && types is null
            && configuration is null)
        {
            throw Missing();
        }

        if (ScimDiscoveryOperation.Precondition(context, request.Conditions, request.Method) is { } status)
        {
            return status == ScimHttpStatusCodes.NotModified
                ? new ScimHelpOutcome { Answer = ScimDiscoveryAnswer.NotModified }
                : throw ScimDiscoveryOperation.PreconditionFailed(status);
        }

        var sections = context.Services.GetService<IScimHelpContent>() is { } content
            ? await content
                .GetSectionsAsync(context.Caller, configuration?.Access, cancellationToken)
                .ConfigureAwait(false)
            : [];

        var data = new ScimHelpData(
            configuration?.Document,
            types?.Document,
            schemas?.Document,
            configuration?.Access?.Channel,
            !request.ReadsSchemas || !request.ReadsResourceTypes,
            sections);

        return new ScimHelpOutcome
        {
            Answer = ScimDiscoveryAnswer.Document,
            Page = ScimHelpPage.Render(data),
        };
    }

    // WHY: Like a discovery endpoint, the page names its methods only to a caller that may read some part of it.
    private static async Task<ScimHelpOutcome> MethodsAsync(
        ScimOperationContext context,
        ScimHelpRequest request,
        CancellationToken cancellationToken
    )
    {
        ScimDiscoveryEndpoint[] endpoints =
        [
            ScimDiscoveryEndpoint.ServiceProviderConfig, ScimDiscoveryEndpoint.Schemas,
            ScimDiscoveryEndpoint.ResourceTypes,
        ];

        foreach (var endpoint in endpoints)
        {
            if ((endpoint == ScimDiscoveryEndpoint.Schemas && !request.ReadsSchemas)
                || (endpoint == ScimDiscoveryEndpoint.ResourceTypes && !request.ReadsResourceTypes))
            {
                continue;
            }

            var answer = await ReadAsync(context, request, endpoint, request.Method, cancellationToken)
                .ConfigureAwait(false);

            if (answer is { Allow: { } allow })
            {
                return new ScimHelpOutcome
                {
                    Answer = ScimDiscoveryAnswer.Methods,
                    Allow = allow,
                };
            }
        }

        throw Missing();
    }

    private static Task<ScimDiscoveryOutcome?> ReadAsync(
        ScimOperationContext context,
        ScimHelpRequest request,
        ScimDiscoveryEndpoint endpoint,
        CancellationToken cancellationToken
    ) => ReadAsync(context, request, endpoint, ScimHttpMethods.Get, cancellationToken);

    /// <summary>Reads one discovery endpoint as the caller, or returns null when the caller may not read it.</summary>
    private static async Task<ScimDiscoveryOutcome?> ReadAsync(
        ScimOperationContext context,
        ScimHelpRequest request,
        ScimDiscoveryEndpoint endpoint,
        string method,
        CancellationToken cancellationToken
    )
    {
        var read = new ScimDiscoveryRequest
        {
            Endpoint = endpoint,
            Id = null,
            Method = method,
            Admission = request.Admission,
            Conditions = ScimConditionFields.None,
            HasFilter = static () => false,
            ResolveId = static id => id,
            Channel = request.Channel,
        };

        try
        {
            return await ScimDiscoveryOperation
                .ExecuteAsync(context, read, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (error.Status == ScimHttpStatusCodes.NotFound)
        {
            return null;
        }
    }

    private static ScimProtocolException Missing() => new(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
}
