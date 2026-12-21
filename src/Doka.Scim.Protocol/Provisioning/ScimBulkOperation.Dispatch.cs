namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimBulkOperation
{
    /// <summary>Authorizes one Bulk operation under the binding of the running Bulk request.</summary>
    internal static Task<ScimProvisioningAccess> EnsureAccessAsync(
        ScimOperationContext context,
        ScimBulkCommand command,
        CancellationToken cancellationToken
    ) => EnsureAccessAsync(
        context.Services,
        context.Caller,
        context.Get<ScimBulkBinding>() ?? throw ScimResourceOperation.Missing(),
        command,
        true,
        cancellationToken);

    private static async Task<ScimProvisioningAccess> EnsureAccessAsync(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimBulkBinding binding,
        ScimBulkCommand command,
        bool remember,
        CancellationToken cancellationToken
    )
    {
        var access = await ScimResourceOperation
            .AuthorizeAsync(
                services,
                caller,
                binding.ChannelId,
                ScimChannelKind.Scim,
                command.ResourceType,
                command.Method,
                command.ResourceId,
                cancellationToken)
            .ConfigureAwait(false);

        if (binding.TenantId != access.Scope.TenantId
            || binding.SourceId != access.Scope.SourceId
            || !string.Equals(
                binding.ServiceBase.AbsoluteUri.TrimEnd('/'),
                access.ServiceBase.AbsoluteUri.TrimEnd('/'),
                StringComparison.Ordinal))
        {
            throw ScimResourceOperation.Missing();
        }

        ScimOperationCapabilities.CheckMethod(access, command.Method);
        access = access.WithReferenceCatalog(binding.Catalog);
        if (binding.SubjectFor(command) is { } subject)
        {
            if (subject.ResourceId != command.ResourceId
                || subject.ResourceType != command.ResourceType
                || !binding.SameSubjectContext(command, access))
            {
                throw ScimResourceOperation.Missing();
            }

            await RequireSubjectAsync(services, caller, subject, access, command.Method, cancellationToken)
                .ConfigureAwait(false);
        }

        if (remember)
        {
            binding.Release?.Remember(command, access);
        }

        return access;
    }

    internal static async Task RequireSubjectAsync(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimMeBinding subject,
        ScimProvisioningAccess access,
        string method,
        CancellationToken cancellationToken
    )
    {
        if (access.Capabilities?.Me == false
            || subject.TenantId != access.Scope.TenantId
            || subject.SourceId != access.Scope.SourceId
            || services.GetService<IScimMeResolver>() is not { } resolver
            || await resolver
                .ResolveAsync(caller, ScimResourceOperation.OperationFor(method, subject.ResourceId), cancellationToken)
                .ConfigureAwait(false)
            != subject)
        {
            throw ScimResourceOperation.Missing();
        }
    }

    internal static async Task<ScimBulkOutcome> DispatchAsync(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimBulkBinding binding,
        ScimBulkCommand command,
        IServiceProvider? writeServices,
        CancellationToken cancellationToken
    )
    {
        // WHY: The budget of one Bulk operation starts before its authorization, like that of a single request.
        using var budget = ScimOperationBudget.StartWrite(services, cancellationToken);
        try
        {
            return await DispatchAsync(services, caller, binding, command, budget, writeServices)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (budget.GetTimeout(error) is ScimProtocolException timeout)
        {
            throw timeout;
        }
    }

    private static async Task<ScimBulkOutcome> DispatchAsync(
        IServiceProvider services,
        ClaimsPrincipal caller,
        ScimBulkBinding binding,
        ScimBulkCommand command,
        ScimOperationBudget budget,
        IServiceProvider? writeServices
    )
    {
        var cancellationToken = budget.Token;
        var type = command.ResourceType;
        var access = await EnsureAccessAsync(services, caller, binding, command, true, cancellationToken)
            .ConfigureAwait(false);

        var subject = binding.SubjectFor(command);
        HashSet<(string Schema, string Path)>? fields = null;
        if (subject is { RedirectToResource: false }
            && command.Method != ScimHttpMethods.Delete)
        {
            fields = [];
            access = access.ObserveWriteFields(fields);
        }

        var subjectCheck = new SubjectCheck(services, caller, binding, command, access, fields);
        if (subject?.RedirectToResource == true)
        {
            var store =
                (writeServices ?? services).GetRequiredService<IScimResourceService>() as IScimSubjectRedirectStore
                ?? throw new ScimProtocolException(
                    ScimHttpStatusCodes.ServiceUnavailable,
                    null,
                    "Subject target verification is unavailable.");

            return await RedirectSubjectAsync(store, budget, access, command, subject.BoundResourceId, subjectCheck)
                .ConfigureAwait(false);
        }

        var condition = ScimEntityTagCondition.ParseBulk(
            command.Method,
            command.Version is { } version
                ? JsonSerializer.SerializeToElement(version)
                : default);

        // WHY: The Bulk request was mapped before planning; only the members that remain undefined are checked here.
        var bytes = ScimUnknownMemberNotice.Check(
            services,
            caller,
            access,
            type,
            command.Method,
            command.CopyDataUtf8(),
            binding.MaximumJsonDepth);

        // WHY: Bulk version identifies the addressed resource independently of the outer response selection.
        var projection = new ScimResourceProjection(type, access.CanReadSchema, access.CanReadField);
        var service = (writeServices ?? services).GetRequiredService<IScimResourceService>();
        var result = await budget
            .WriteAsync(budgetCancellationToken => new ScimResourceOperation.StoreWrite
            {
                Service = service,
                Access = access,
                Type = type,
                Method = command.Method,
                Id = command.ResourceId,
                Bytes = bytes,
                Include = binding.Include,
                Exclude = binding.Exclude,
                Projection = projection,
                MediaType = "application/scim+json",
                Condition = tag => condition?.MatchesStrong(true, tag) == false
                    ? ScimHttpStatusCodes.PreconditionFailed
                    : null,
                MaximumJsonDepth = binding.MaximumJsonDepth,
                MemberAgreementApplied = binding.MemberUseFor(command.OriginalIndex) is not null,
                MemberCarriers = binding.MemberCarriersFor(command.OriginalIndex),
                Aggregate = true,
                IncludeSuccessBody = services.GetService<ScimBulkOptions>()
                        ?.IncludeSuccessResponses
                    ?? true,
                MaximumPatchOperations = binding.MaximumPatchOperations,
                PatchPathLimits = binding.PatchPathLimits,
                ProofServices = services,
                ProofOrigin = command.OriginalIndex is { } ordinal
                    ? FormattableString.Invariant($"bulk-{ordinal}")
                    : null,
                ProofCondition = command.Version,
                BindResponse = binding.Release is { } release
                    ? supplied => release.Bind(command, access, supplied)
                    : null,
                MeSubjectKey = subject?.KeyFor(access.Scope),
                AllowAggregateCredentials = binding.Release?.AllowsNativeCredentials(access) == true,
            }.RunAsync(
                null,
                subject is null
                    ? null
                    : subjectCheck.ValidateAsync,
                budgetCancellationToken))
            .ConfigureAwait(false);

        return new ScimBulkOutcome(
            result.Status,
            result.Location,
            result.Id,
            result.Representation?.EntityTag,
            result.Document is null
                ? null
                : JsonSerializer.SerializeToElement(result.Document));
    }

    /// <summary>
    ///     Answers a subject alias operation with a redirect once the store confirms that the bound resource exists
    ///     and permits the method, and the subject still holds.
    /// </summary>
    private static async Task<ScimBulkOutcome> RedirectSubjectAsync(
        IScimSubjectRedirectStore store,
        ScimOperationBudget budget,
        ScimProvisioningAccess access,
        ScimBulkCommand command,
        string resourceId,
        SubjectCheck subjectCheck
    )
    {
        var type = command.ResourceType;
        if (!await budget
            .ReadAsync(budgetCancellationToken => store.CanRedirectAsync(
                access.Scope,
                type,
                resourceId,
                command.Method,
                budgetCancellationToken))
            .ConfigureAwait(false))
        {
            throw ScimResourceOperation.Missing();
        }

        await subjectCheck
            .ValidateAsync(budget.Token)
            .ConfigureAwait(false);

        return new ScimBulkOutcome(
            ScimHttpStatusCodes.PermanentRedirect,
            ScimProvisioningSelection.Location(access, type, resourceId),
            resourceId,
            null,
            null);
    }
}
