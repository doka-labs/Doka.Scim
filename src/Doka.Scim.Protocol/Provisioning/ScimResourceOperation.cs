namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Runs one operation on a single resource or on the subject alias without depending on a transport.</summary>
internal static partial class ScimResourceOperation
{
    /// <summary>Runs the operation of the request, on the subject alias when it names no resource type.</summary>
    internal static async Task<ScimResourceOperationOutcome> ExecuteAsync(
        ScimOperationContext context,
        ScimResourceOperationRequest request,
        CancellationToken cancellationToken
    )
    {
        // WHY: The budget starts before the subject resolution and the first authorization so that a stalled host
        // resolver is bounded too.
        using var budget = ScimOperationBudget.Enter(
            context,
            context.Method is not (ScimHttpMethods.Get or ScimHttpMethods.Head),
            cancellationToken);

        try
        {
            var type = request.Type;
            var id = request.Id;
            ScimMeBinding? alias = null;
            if (type is null)
            {
                (type, alias) = await ResolveSubjectAsync(context, request.AliasTypes, budget.Token)
                    .ConfigureAwait(false);

                id = alias.ResourceId;
            }

            RequireCleanHostUnit(context);

            return await ExecuteEnteredAsync(
                    context,
                    request,
                    new Target(type, id, alias),
                    cancellationToken,
                    budget.Token)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (!request.ResponseStarted() && budget.IsTimeout(error))
        {
            throw budget.GetTimeout(error);
        }
    }

    private static async Task<(ScimResourceTypeDefinition Type, ScimMeBinding Alias)> ResolveSubjectAsync(
        ScimOperationContext context,
        ScimResourceTypeDefinition[]? aliasTypes,
        CancellationToken cancellationToken
    )
    {
        var operation = context.Method switch
        {
            ScimHttpMethods.Post => ScimProvisioningOperation.Create,
            ScimHttpMethods.Put => ScimProvisioningOperation.Replace,
            ScimHttpMethods.Patch => ScimProvisioningOperation.Patch,
            ScimHttpMethods.Delete => ScimProvisioningOperation.Delete,
            _ => ScimProvisioningOperation.Read,
        };

        var resolver = context.Services.GetService<IScimMeResolver>()
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.NotImplemented,
                null,
                "The subject alias is unavailable.");

        var alias = await resolver
            .ResolveAsync(context.Caller, operation, cancellationToken)
            .ConfigureAwait(false);

        var type = aliasTypes?.SingleOrDefault(candidate => ReferenceEquals(candidate, alias?.ResourceType));
        if (alias is null
            || type is null
            || (operation == ScimProvisioningOperation.Create
                ? alias.ResourceId is not null
                : string.IsNullOrEmpty(alias.ResourceId)))
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");
        }

        return (type, alias);
    }

    // WHY: A write commits in a unit of work of its own. Refusing here answers with a SCIM error before any effect
    // instead of failing inside the store once the write has been admitted.
    private static void RequireCleanHostUnit(
        ScimOperationContext context
    )
    {
        if (context.Method is ScimHttpMethods.Get or ScimHttpMethods.Head
            || context.Services.GetService<IScimResourceService>() is not IScimHostUnitOfWork host)
        {
            return;
        }

        if (host.HasTransaction
            || host.HasPendingChanges)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "A SCIM write cannot run inside a host transaction or beside unsaved host changes.");
        }
    }

    private static async Task<ScimResourceOperationOutcome> ExecuteEnteredAsync(
        ScimOperationContext context,
        ScimResourceOperationRequest request,
        Target target,
        CancellationToken callerCancellationToken,
        CancellationToken cancellationToken
    )
    {
        var (type, id, alias) = target;
        var method = context.Method;
        var access = await AuthorizeAsync(
                context.Services,
                context.Caller,
                context.ChannelId,
                context.Input,
                type,
                method,
                id,
                cancellationToken)
            .ConfigureAwait(false);

        access = access.WithReferenceCatalog(context.Catalog);
        ScimAccessEvidence.Bind(context, access.Scope);
        CheckAlias(alias, access, type, id);
        ScimOperationCapabilities.CheckMethod(access, method);
        if (alias?.RedirectToResource == true)
        {
            if (id is null
                || method == ScimHttpMethods.Post)
            {
                throw Missing();
            }

            return new ScimResourceOperationOutcome
            {
                Answer = ScimResourceOperationAnswer.Redirect,
                Status = ScimHttpStatusCodes.PermanentRedirect,
                Location = await VerifiedSubjectLocationAsync(
                        context,
                        request,
                        alias,
                        access,
                        type,
                        id,
                        cancellationToken)
                    .ConfigureAwait(false),
            };
        }

        if (alias is not null
            && id is not null)
        {
            // WHY: RFC 7644 section 3.11 lets a client learn the permanent location behind the alias from every
            // answer, including HTTP 429 and server errors that leave no chance to check the resource again.
            // https://www.rfc-editor.org/rfc/rfc7644#section-3.11
            request.BoundSubject?.Invoke(ScimProvisioningSelection.Location(access, type, id));
        }

        try
        {
            return await ProcessAsync(context, request, target, access, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ScimProtocolException error) when (alias is not null
            && id is not null
            && !request.ResponseStarted()
            && error.Status is >= ScimHttpStatusCodes.BadRequest
                and < ScimHttpStatusCodes.InternalServerError
                and not (ScimHttpStatusCodes.Unauthorized
                or ScimHttpStatusCodes.NotFound
                or ScimHttpStatusCodes.TooManyRequests)
            && error.Location is null)
        {
            // WHY: Input validation can fail before the store has checked that the bound resource exists and permits
            // this method.
            try
            {
                error.Location = await VerifiedSubjectLocationAsync(
                        context,
                        request,
                        alias,
                        access,
                        type,
                        id,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ScimProtocolException failure)
            {
                ScimSubjectLocationLog.Omitted(context, failure);
                error.LocationWithheld = true;
            }
            catch (Exception failure) when (ScimDatabaseFailure.CanReport(
                failure,
                request.ResponseStarted(),
                callerCancellationToken))
            {
                ScimSubjectLocationLog.Omitted(context, failure);
                error.LocationWithheld = true;
            }

            throw;
        }
    }

    private static void CheckAlias(
        ScimMeBinding? alias,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string? id
    )
    {
        if (alias is not null
            && (alias.TenantId != access.Scope.TenantId
                || alias.SourceId != access.Scope.SourceId
                || alias.ResourceType != type
                || alias.ResourceId != id))
        {
            throw Missing();
        }

        if (alias is not null
            && access.Capabilities?.Me == false)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotImplemented, null, "The subject alias is disabled.");
        }
    }

    private static async Task<string> VerifiedSubjectLocationAsync(
        ScimOperationContext context,
        ScimResourceOperationRequest request,
        ScimMeBinding alias,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string id,
        CancellationToken cancellationToken
    )
    {
        var method = context.Method;
        var store = context.Services.GetRequiredService<IScimResourceService>() as IScimSubjectRedirectStore
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "Subject target verification is unavailable.");

        await using (await ScimAdmissionGuard
            .EnterAsync(context, request.Admission, cancellationToken)
            .ConfigureAwait(false))
        {
            if (!await ScimOperationBudget
                .ReadAsync(
                    context,
                    budgetCancellationToken => store.CanRedirectAsync(
                        access.Scope,
                        type,
                        id,
                        method,
                        budgetCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false))
            {
                throw Missing();
            }
        }

        var released = await ReauthorizeSubjectAsync(
                context,
                alias,
                access,
                type,
                method,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        return ScimProvisioningSelection.Location(released, type, id);
    }

    private static Task<ScimResourceOperationOutcome> ProcessAsync(
        ScimOperationContext context,
        ScimResourceOperationRequest request,
        Target target,
        ScimProvisioningAccess access,
        CancellationToken cancellationToken
    )
    {
        var (type, id, alias) = target;
        var (include, exclude) = request.ReadSelection();
        (include, exclude) = ScimMemberAgreement.MapSelection(
            context,
            access.Scope.TenantId,
            access.Scope.SourceId,
            [type],
            include,
            exclude);

        var projection = new ScimResourceProjection(type, access.CanReadSchema, access.CanReadField, include, exclude);
        var service = context.Services.GetRequiredService<IScimResourceService>();
        var headers = ScimHttpPreconditions.Parse(
            request.Conditions,
            context.Services.GetService<TimeProvider>() ?? TimeProvider.System);

        var selection = new ResourceSelection(include, exclude, projection, request.MediaType, service);
        if (context.Method is ScimHttpMethods.Get or ScimHttpMethods.Head)
        {
            return ReadResourceAsync(
                context,
                request,
                new ResourceRead(
                    context,
                    type,
                    id ?? throw new InvalidOperationException("A resource read names its resource."),
                    alias,
                    access,
                    selection),
                headers,
                cancellationToken);
        }

        return WriteResourceAsync(
            context,
            request,
            new ResourceChange(context, request, target, access, selection, headers),
            cancellationToken);
    }

    private static async Task<ScimProvisioningAccess> ReauthorizeWriteAsync(
        ScimOperationContext context,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string? id,
        CancellationToken cancellationToken
    )
    {
        var method = context.Method;
        var current = await AuthorizeAsync(
                context.Services,
                context.Caller,
                context.ChannelId,
                context.Input,
                type,
                method,
                id,
                cancellationToken)
            .ConfigureAwait(false);

        if (!current.HasSameReadContext(access)
            || current.CompatibilityProfile != access.CompatibilityProfile)
        {
            throw Missing();
        }

        ScimOperationCapabilities.CheckMethod(current, method);

        return current.WithReferenceCatalog(context.Catalog);
    }

    /// <summary>
    ///     Requires the caller to still be bound to the subject and to hold the read context of the access for the
    ///     method, and returns the current access.
    /// </summary>
    internal static async Task<ScimProvisioningAccess> ReauthorizeSubjectAsync(
        ScimOperationContext context,
        ScimMeBinding alias,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string method,
        string? reservedCreationId,
        CancellationToken cancellationToken
    )
    {
        var id = alias.ResourceId;
        var binding = await context
            .Services
            .GetRequiredService<IScimMeResolver>()
            .ResolveAsync(context.Caller, OperationFor(method, id), cancellationToken)
            .ConfigureAwait(false);

        if (binding != alias
            && !(reservedCreationId is not null
                && method == ScimHttpMethods.Post
                && id is null
                && binding == alias with { ResourceId = reservedCreationId }))
        {
            throw Missing();
        }

        var current = await AuthorizeAsync(
                context.Services,
                context.Caller,
                context.ChannelId,
                context.Input,
                type,
                method,
                id,
                cancellationToken)
            .ConfigureAwait(false);

        if (!current.HasSameReadContext(access)
            || current.Capabilities?.Me == false
            || current.CompatibilityProfile != access.CompatibilityProfile)
        {
            throw Missing();
        }

        ScimOperationCapabilities.CheckMethod(current, method);

        return current.WithReferenceCatalog(context.Catalog);
    }

    internal static ScimProtocolException Missing() => new(ScimHttpStatusCodes.NotFound, null, "Resource not found.");

    private static ScimProtocolException Rejected(
        int status
    ) => new(status, null, "A request precondition was not met.");

    internal sealed record WriteResult(
        int Status,
        string Id,
        string Location,
        JsonObject? Document,
        ScimSelectedRepresentation? Representation,
        bool Unchanged = false,
        DateTimeOffset? LastModified = null
    )
    {
        public override string ToString() => nameof(WriteResult);
    }

    /// <summary>The addressed resource, with the subject binding when it came through the alias.</summary>
    private sealed record Target(
        ScimResourceTypeDefinition Type,
        string? Id,
        ScimMeBinding? Alias
    );
}
