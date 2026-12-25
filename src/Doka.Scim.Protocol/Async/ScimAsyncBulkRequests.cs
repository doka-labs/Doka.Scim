namespace Doka.Scim.Protocol.Async;

internal static partial class ScimAsyncBulkRequests
{
    /// <summary>
    ///     Accepts the Bulk request for asynchronous execution when every part is authorized for it, and returns
    ///     the action that answers the request once the parts are durable. Returns null when the request runs
    ///     through the normal Bulk pipeline instead.
    /// </summary>
    internal static async Task<Func<CancellationToken, Task<ScimBulkOperationOutcome>>?> TryAcceptAsync(
        ScimOperationContext context,
        (ScimAsyncChannel Channel, Func<ScimOperationContext, ScimBodyLimits> BodyLimits) channel,
        ScimDiscoveryAccess discovery,
        ScimBulkRequest request,
        ScimBulkBinding binding,
        CancellationToken cancellationToken
    )
    {
        var services = context.Services;
        var bodyOptions = channel.BodyLimits(context);
        var options = services.GetService<ScimAsyncOptions>();
        if (options is not { Enabled: true })
        {
            return null;
        }

        var mode = options.EffectiveMode(discovery.Capabilities);
        if (mode == ScimAsyncMode.None)
        {
            return null;
        }

        var preferred = ScimAsyncRequests.TryPreference(channel.Channel.Prefer, out var wait);

        if (!preferred
            && mode == ScimAsyncMode.Request)
        {
            return null;
        }

        if (services.GetService<IScimAsyncAuthority>() is not { } authority
            || services.GetService<IScimAsyncStore>() is not { } store)
        {
            return null;
        }

        if (!await CanCreateTargetsAsync(context, discovery, request, authority, cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        var plan = ScimBulkExecutor.PlanAsyncAcceptance(
            request,
            discovery.ResourceTypes,
            discovery.ServiceBase,
            bodyOptions.PatchPathLimits);

        if (plan is null)
        {
            return null;
        }

        var acceptance = new Acceptance(
            (context, channel.Channel),
            discovery,
            request,
            binding,
            bodyOptions,
            authority,
            store,
            options,
            plan);

        if (!await acceptance
            .TryAddPartsAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        await acceptance
            .ReauthorizeAliasesAsync(cancellationToken)
            .ConfigureAwait(false);

        await store
            .AcceptBatchAsync(acceptance.Requests, cancellationToken)
            .ConfigureAwait(false);

        acceptance.StartWaiting(preferred, wait);

        return acceptance.RespondAsync;
    }

    /// <summary>
    ///     Requires the host to grant asynchronous creation for every resource type the request may create, under
    ///     the access and reference catalog of the normal pipeline.
    /// </summary>
    private static async Task<bool> CanCreateTargetsAsync(
        ScimOperationContext context,
        ScimDiscoveryAccess discovery,
        ScimBulkRequest request,
        IScimAsyncAuthority authority,
        CancellationToken cancellationToken
    )
    {
        var targets = request.CreateTargets(discovery.ResourceTypes);

        // WHY: Index access avoids the enumerator behind the list interface.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < targets.Count; i++)
        {
            var type = targets[i];
            var grant = await authority
                .ResolveAsync(context.Caller, type.Name, ScimHttpMethods.Post, null, false, cancellationToken)
                .ConfigureAwait(false);

            if (grant is null
                || grant.Scope.TenantId != discovery.TenantId
                || grant.Scope.SourceId != discovery.SourceId)
            {
                return false;
            }

            try
            {
                var access = await ScimBulkOperation
                    .EnsureAccessAsync(
                        context,
                        new ScimBulkCommand(ScimHttpMethods.Post, type, null, null, null),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!ScimAsyncRequests.Matches(grant, access.Scope, type)
                    || ScimAsyncReferenceCatalog.BindForAcceptance(access, grant) is null)
                {
                    return false;
                }
            }
            catch (ScimProtocolException error) when (!error.IsProviderFailure)
            {
                // WHY: The normal Bulk pipeline gives every refused operation its own result. A failure of the
                // provider is no refusal: nothing is stored yet, so the client can repeat the whole request.
                return false;
            }
        }

        return true;
    }
}
