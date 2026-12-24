namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Runs one Bulk request without depending on a transport.</summary>
internal static partial class ScimBulkOperation
{
    /// <summary>
    ///     Plans the Bulk request under admission, then lets the channel accept it for asynchronous execution or runs
    ///     it and releases the response.
    /// </summary>
    internal static async Task<ScimBulkOperationOutcome> ExecuteAsync(
        ScimOperationContext context,
        ScimBulkOperationRequest request,
        CancellationToken cancellationToken
    )
    {
        // WHY: The budget starts at request entry and bounds grant resolution and planning; it pauses while the
        // body arrives and while admission waits. Every Bulk operation then runs under a budget of its own.
        using var planning = ScimOperationBudget.Enter(context, false, cancellationToken);
        try
        {
            var resolver = ScimChannelDiscoveryResolver.For(context.Services, context.ChannelId, context.Input);
            var grant = await ResolveGrantAsync(context, resolver, planning.Token)
                .ConfigureAwait(false);

            var bulkDisabled = grant.Capabilities?.Bulk == false;
            var allow = bulkDisabled
                ? ScimHttpMethods.Options
                : "POST, OPTIONS";

            if (!request.IsPost)
            {
                return new ScimBulkOperationOutcome
                {
                    Answer = ScimBulkOperationAnswer.Method,
                    Allow = allow,
                };
            }

            context.Set(new ScimBulkAllow(allow));
            if (bulkDisabled)
            {
                throw new ScimProtocolException(ScimHttpStatusCodes.NotImplemented, null, "Bulk is disabled.");
            }

            var channel = ScimChannelAccessResolver.Demand(
                context.Services,
                context.Caller,
                context.ChannelId,
                context.Input,
                ScimChannelOperations.Bulk);

            RequireCleanHostUnit(context);

            return await ProcessAsync(
                    context,
                    request,
                    (grant, resolver, channel.CompatibilityProfile),
                    planning,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (!request.ResponseStarted()
            && planning.GetTimeout(error) is ScimProtocolException timeout)
        {
            throw timeout;
        }
        finally
        {
            context.Set<ScimBulkBinding>(null);
        }
    }

    /// <summary>Resolves the discovery grant that scopes the Bulk endpoint.</summary>
    private static async Task<ScimDiscoveryAccess> ResolveGrantAsync(
        ScimOperationContext context,
        IScimDiscoveryAccessResolver resolver,
        CancellationToken cancellationToken
    )
    {
        var grant = await resolver
                .ResolveAsync(context.Caller, ScimDiscoveryEndpoint.ServiceProviderConfig, cancellationToken)
                .ConfigureAwait(false)
            ?? throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "The Bulk endpoint is unavailable.");

        grant = grant.ForEndpoint(context.Catalog);
        ScimAccessEvidence.Bind(context, grant.TenantId, grant.SourceId);

        return grant;
    }

    private static void RequireCleanHostUnit(
        ScimOperationContext context
    )
    {
        // WHY: Each operation commits in a unit of work of its own. Inside a transaction of the host the
        // operations would either leave that transaction silently or wait for locks it holds.
        if (context.Services.GetService<IScimResourceService>() is IScimHostUnitOfWork { HasTransaction: true })
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "A Bulk request cannot run inside a host transaction.");
        }
    }

    /// <summary>
    ///     Reads and binds the Bulk request under admission, then accepts it for asynchronous execution or runs it
    ///     and releases the response.
    /// </summary>
    private static async Task<ScimBulkOperationOutcome> ProcessAsync(
        ScimOperationContext context,
        ScimBulkOperationRequest request,
        (ScimDiscoveryAccess Grant, IScimDiscoveryAccessResolver Resolver, ScimCompatibilityProfile Profile) scope,
        ScimOperationBudget planning,
        CancellationToken cancellationToken
    )
    {
        var grant = scope.Grant;
        var planningCancellationToken = planning.Token;
        var hostOptions = context.Services.GetService<ScimBulkOptions>();
        var limits = ScimBulkOptions.EffectiveLimits(hostOptions, grant.Capabilities);
        var options = hostOptions ?? ScimBulkOptions.Default;
        var catalog = Catalog(context, grant);
        var (include, exclude) = request.ReadSelection(catalog?.Schemas);
        var bytes = await request
            .ReadBodyAsync(limits.Bytes, planningCancellationToken)
            .ConfigureAwait(false);

        var capacity = request.Admission();
        (include, exclude) = ScimMemberAgreement.MapSelection(
            context,
            grant.TenantId,
            grant.SourceId,
            grant.ResourceTypes,
            include,
            exclude);

        var binding = Bind(context, request, (grant, scope.Profile), catalog, include, exclude);
        context.Set(binding);
        Func<CancellationToken, Task<ScimBulkOperationOutcome>>? accepted;
        await using (var reservation = options.ReserveSerialRequest
            ? await ScimAdmissionGuard
                .EnterAsync(context.Services, capacity, ScimAdmissionUse.SerialReservation, cancellationToken)
                .ConfigureAwait(false)
            : null)
        {
            var execution = new ScimBulkAdmission(
                context,
                binding,
                options,
                capacity,
                reservation is not null,
                (request.ResponseStarted, cancellationToken));

            var bulk = await PlanAsync(
                    context,
                    request,
                    (grant, binding, execution),
                    bytes,
                    limits,
                    planningCancellationToken)
                .ConfigureAwait(false);

            planning.CheckReadCompleted();
            planning.Dispose();

            accepted = request.Async is { } channel
                ? await ScimAsyncBulkRequests
                    .TryAcceptAsync(context, (channel, request.BodyLimits), grant, bulk, binding, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            if (accepted is null)
            {
                return new ScimBulkOperationOutcome
                {
                    Answer = ScimBulkOperationAnswer.Result,
                    Result = await RunAsync(
                            context,
                            request,
                            (grant, scope.Resolver),
                            bulk,
                            (execution, binding, options),
                            cancellationToken)
                        .ConfigureAwait(false),
                };
            }
        }

        return await accepted(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Applies the client agreements to the admitted body, parses it and binds its subject aliases.</summary>
    private static async Task<ScimBulkRequest> PlanAsync(
        ScimOperationContext context,
        ScimBulkOperationRequest request,
        (ScimDiscoveryAccess Grant, ScimBulkBinding Binding, ScimBulkAdmission Execution) admitted,
        ReadOnlyMemory<byte> bytes,
        (int Operations, int Bytes) limits,
        CancellationToken planningCancellationToken
    )
    {
        var (grant, binding, execution) = admitted;
        await using (await execution
            .EnterAsync(planningCancellationToken)
            .ConfigureAwait(false))
        {
            var effective = await ScimDuplicateAgreement
                .ApplyBulkAsync(
                    context,
                    binding.ForAgreements(),
                    request.BodyLimits,
                    grant.ResourceTypes,
                    bytes,
                    limits.Operations,
                    (index, method, token) => binding.BindSubjectAsync(
                        context,
                        index,
                        method,
                        grant.ResourceTypes,
                        token),
                    planningCancellationToken)
                .ConfigureAwait(false);

            var bulk = Parse(context, grant, binding, effective, limits);

            bulk = await binding
                .BindSubjectsAsync(context, bulk, grant.ResourceTypes, planningCancellationToken)
                .ConfigureAwait(false);

            return ScimMemberAgreement.MapBulk(context, binding.ForAgreements(), grant.ResourceTypes, bulk);
        }
    }

    /// <summary>Runs every operation of the request and releases the response under current authorization.</summary>
    private static async Task<JsonObject> RunAsync(
        ScimOperationContext context,
        ScimBulkOperationRequest request,
        (ScimDiscoveryAccess Grant, IScimDiscoveryAccessResolver Resolver) scope,
        ScimBulkRequest bulk,
        (ScimBulkAdmission Execution, ScimBulkBinding Binding, ScimBulkOptions Options) admitted,
        CancellationToken cancellationToken
    )
    {
        var (grant, resolver) = scope;
        var (execution, binding, options) = admitted;
        var nativeResponse = options.IncludeSuccessResponses && WritesDevices(bulk, grant);
        binding.Release = new ScimBulkResponseRelease(
            bulk.Entries.Length,
            nativeResponse
            && await request
                .TransportQualifiedAsync()
                .ConfigureAwait(false),
            binding.Include,
            binding.Exclude);

        var result = await ScimBulkExecutor
            .ExecuteAsync(
                bulk,
                grant.ResourceTypes,
                grant.ServiceBase,
                execution.ExecuteSingleAsync,
                options.IncludeSuccessResponses,
                filterLimits: binding.PatchPathLimits,
                execution: execution,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        await using (await execution
            .EnterAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return await ScimOperationBudget
                .ReadAsync(
                    context.Services,
                    budgetCancellationToken => binding.Release.VerifyAsync(
                        context,
                        request,
                        (binding, resolver),
                        result,
                        cancellationToken,
                        budgetCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private static ScimResourceCatalog? Catalog(
        ScimOperationContext context,
        ScimDiscoveryAccess grant
    ) => context.Catalog
        ?? (grant.ResourceTypes.IsEmpty
            ? null
            : new ScimResourceCatalog(grant.ResourceTypes));

    private static ScimBulkBinding Bind(
        ScimOperationContext context,
        ScimBulkOperationRequest request,
        (ScimDiscoveryAccess Grant, ScimCompatibilityProfile Profile) scope,
        ScimResourceCatalog? catalog,
        string[]? include,
        string[]? exclude
    )
    {
        var grant = scope.Grant;
        var limits = request.BodyLimits(context);

        return new ScimBulkBinding(
            grant.TenantId,
            grant.SourceId,
            grant.ServiceBase,
            limits.MaximumJsonDepth,
            limits.MaximumPatchOperations,
            limits.PatchPathLimits,
            catalog)
        {
            Include = include,
            Exclude = exclude,
            ChannelId = context.ChannelId,
            Profile = scope.Profile,
        };
    }

    private static ScimBulkRequest Parse(
        ScimOperationContext context,
        ScimDiscoveryAccess grant,
        ScimBulkBinding binding,
        ReadOnlyMemory<byte> effective,
        (int Operations, int Bytes) limits
    ) => ScimBulkRequest
        .Parse(
            effective,
            limits.Operations,
            Math.Max(limits.Bytes, effective.Length),
            binding.MaximumJsonDepth,
            binding.MaximumPatchOperations)
        .WithInventory(
            context.Services.GetService<ScimResourceIdAllocator>() ?? ScimResourceIdAllocator.Default,
            grant.TenantId,
            grant.SourceId)
        .WithProfile(binding.Profile);

    /// <summary>
    ///     Gets whether a part writes a device or endpoint application whose response may carry credentials.
    /// </summary>
    private static bool WritesDevices(
        ScimBulkRequest request,
        ScimDiscoveryAccess grant
    ) => request.Entries.Any(entry
        => entry.Method is ScimHttpMethods.Post or ScimHttpMethods.Put or ScimHttpMethods.Patch
        && entry.Path is { } path
        && ScimBulkRequest.ResolveTarget(entry.Method, path, grant.ResourceTypes, out _) is { } type
        && (type.BaseSchema.Id == ScimDeviceSchemas.Device.Id
            || type.BaseSchema.Id == ScimDeviceSchemas.EndpointApp.Id));
}
