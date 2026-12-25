namespace Doka.Scim.Protocol.Provisioning;

internal sealed class ScimBulkResponseRelease
{
    private readonly Entry?[] _entries;
    private readonly string[]? _exclude;
    private readonly string[]? _include;
    private readonly bool _secureTransport;

    public ScimBulkResponseRelease(
        int count,
        bool secureTransport,
        string[]? include,
        string[]? exclude
    )
    {
        _secureTransport = secureTransport;
        _include = include;
        _exclude = exclude;
        _entries = new Entry?[count];
    }

    internal void Remember(
        ScimBulkCommand command,
        ScimProvisioningAccess access
    ) => _entries[Position(command)] = new Entry(
        command.ResourceType,
        command.Method,
        command.ResourceId,
        access,
        [],
        null);

    /// <summary>Gets the request position that the executor assigns to every command it dispatches.</summary>
    private static int Position(
        ScimBulkCommand command
    ) => command.OriginalIndex
        ?? throw new InvalidOperationException("A Bulk command reached the release without its request position.");

    /// <summary>Requires a member of the response that the executor always writes.</summary>
    private static JsonNode Written(
        JsonNode? member
    ) => member ?? throw new InvalidOperationException("The Bulk response lacks a member that the executor writes.");

    internal ScimResourceProjection Bind(
        ScimBulkCommand command,
        ScimProvisioningAccess access,
        IReadOnlyCollection<string> supplied
    )
    {
        var type = command.ResourceType;
        var projection = Project(type, access, supplied, AllowsNativeCredentials(access), _include, _exclude);
        var variant = ScimProvisioningSelection.Variant(type, access, projection, "application/scim+json");
        _entries[Position(command)] = new Entry(
            type,
            command.Method,
            command.ResourceId,
            access,
            [.. supplied],
            variant);

        return projection;
    }

    internal async Task<JsonObject> VerifyAsync(
        ScimOperationContext context,
        ScimBulkOperationRequest request,
        (ScimBulkBinding Binding, IScimDiscoveryAccessResolver Resolver) admitted,
        JsonObject result,
        CancellationToken callerCancellationToken,
        CancellationToken cancellationToken
    )
    {
        var (binding, resolver) = admitted;
        var grant = await CurrentGrantAsync(context, binding, resolver, cancellationToken)
            .ConfigureAwait(false);

        var rows = Written(result[ScimMessageMembers.Operations])
            .AsArray();

        var catalog = context.Catalog
            ?? (grant.ResourceTypes.IsEmpty
                ? null
                : new ScimResourceCatalog(grant.ResourceTypes));

        bool? transportStillQualified = null;
        Dictionary<ScimResourceTypeDefinition, ScimResourceTypeDefinition> types = [];
        for (var index = 0; index < _entries.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = Written(rows[index])
                .AsObject();

            var status = int.Parse(
                Written(row[ScimMessageMembers.Status])
                    .GetValue<string>(),
                CultureInfo.InvariantCulture);

            var alias = binding.SubjectFor(index);
            if (alias is not null
                && status is ScimHttpStatusCodes.Unauthorized
                    or ScimHttpStatusCodes.NotFound
                    or ScimHttpStatusCodes.TooManyRequests
                    or >= ScimHttpStatusCodes.InternalServerError)
            {
                continue;
            }

            var entry = _entries[index];
            if (entry is null)
            {
                if (status is >= ScimHttpStatusCodes.Ok and < ScimHttpStatusCodes.MultipleChoices
                    or ScimHttpStatusCodes.PermanentRedirect)
                {
                    throw Unavailable();
                }

                continue;
            }

            var type = CurrentType(types, grant, entry);
            if (alias is not null
                && status is >= ScimHttpStatusCodes.BadRequest and < ScimHttpStatusCodes.InternalServerError)
            {
                await LocateSubjectAsync(
                        context,
                        (alias, entry, type, row),
                        request.ResponseStarted,
                        callerCancellationToken,
                        cancellationToken)
                    .ConfigureAwait(false);

                continue;
            }

            transportStillQualified = await VerifyReleaseAsync(
                    context,
                    request.TransportQualifiedAsync,
                    (entry, type, alias),
                    catalog,
                    row[ScimMessageMembers.Response] as JsonObject,
                    transportStillQualified,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return result;
    }

    private static async Task<ScimDiscoveryAccess> CurrentGrantAsync(
        ScimOperationContext context,
        ScimBulkBinding binding,
        IScimDiscoveryAccessResolver resolver,
        CancellationToken cancellationToken
    )
    {
        var grant = (await resolver
            .ResolveAsync(context.Caller, ScimDiscoveryEndpoint.ServiceProviderConfig, cancellationToken)
            .ConfigureAwait(false))?.ForEndpoint(context.Catalog);

        if (grant is null
            || grant.TenantId != binding.TenantId
            || grant.SourceId != binding.SourceId
            || grant.ServiceBase != binding.ServiceBase)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "The Bulk endpoint is unavailable.");
        }

        if (grant.Capabilities?.Bulk == false)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.NotImplemented, null, "Bulk is disabled.");
        }

        return grant;
    }

    /// <summary>Requires the resource type of the entry to be served unchanged under the current grant.</summary>
    private static ScimResourceTypeDefinition CurrentType(
        Dictionary<ScimResourceTypeDefinition, ScimResourceTypeDefinition> types,
        ScimDiscoveryAccess grant,
        Entry entry
    )
    {
        if (types.TryGetValue(entry.Type, out var type))
        {
            return type;
        }

        type = grant.ResourceTypes.FirstOrDefault(candidate => candidate.Id == entry.Type.Id);
        if (type is null
            || (!ReferenceEquals(type, entry.Type)
                && !JsonElement.DeepEquals(
                    JsonSerializer.SerializeToElement(type),
                    JsonSerializer.SerializeToElement(entry.Type))))
        {
            throw Unavailable();
        }

        types.Add(entry.Type, type);

        return type;
    }

    /// <summary>
    ///     Adds the location of the bound resource to a failed subject alias operation when the caller may still
    ///     be redirected to it. A failing check leaves the row without a location.
    /// </summary>
    private static async Task LocateSubjectAsync(
        ScimOperationContext context,
        (ScimMeBinding Alias, Entry Entry, ScimResourceTypeDefinition Type, JsonObject Row) failed,
        Func<bool> responseStarted,
        CancellationToken callerCancellationToken,
        CancellationToken cancellationToken
    )
    {
        var (alias, entry, type, row) = failed;
        try
        {
            if (context.Services.GetRequiredService<IScimResourceService>() is IScimSubjectRedirectStore store
                && await store
                    .CanRedirectAsync(entry.Access.Scope, type, alias.BoundResourceId, entry.Method, cancellationToken)
                    .ConfigureAwait(false))
            {
                var authorized = await ScimResourceOperation
                    .ReauthorizeSubjectAsync(
                        context,
                        alias,
                        entry.Access,
                        type,
                        entry.Method,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                row[ScimMessageMembers.Location] =
                    ScimProvisioningSelection.Location(authorized, type, alias.BoundResourceId);
            }
        }
        catch (ScimProtocolException failure)
        {
            ScimSubjectLocationLog.Omitted(context, failure);
        }
        catch (Exception failure) when (ScimDatabaseFailure.CanReport(
            failure,
            responseStarted(),
            callerCancellationToken))
        {
            ScimSubjectLocationLog.Omitted(context, failure);
        }
    }

    /// <summary>
    ///     Requires the current access to release the row as it was admitted, including native credentials in its
    ///     response. Returns whether the transport still qualifies, once that was checked.
    /// </summary>
    private async Task<bool?> VerifyReleaseAsync(
        ScimOperationContext context,
        Func<CancellationToken, Task<bool>> transportQualifiedAsync,
        (Entry Entry, ScimResourceTypeDefinition Type, ScimMeBinding? Alias) operation,
        ScimResourceCatalog? catalog,
        JsonObject? document,
        bool? transportStillQualified,
        CancellationToken cancellationToken
    )
    {
        var (entry, type, alias) = operation;
        var current = (await ScimResourceOperation
            .AuthorizeAsync(
                context.Services,
                context.Caller,
                context.ChannelId,
                context.Input,
                type,
                entry.Method,
                entry.Id,
                cancellationToken)
            .ConfigureAwait(false)).WithReferenceCatalog(catalog);

        if (!entry.Access.HasSameReadContext(current)
            || entry.Access.CompatibilityProfile != current.CompatibilityProfile)
        {
            throw Unavailable();
        }

        ScimOperationCapabilities.CheckMethod(current, entry.Method);
        if (alias is not null)
        {
            await ScimBulkOperation
                .RequireSubjectAsync(context.Services, context.Caller, alias, current, entry.Method, cancellationToken)
                .ConfigureAwait(false);
        }

        await entry
            .Access
            .VerifyManagerGrantsAsync(current, cancellationToken)
            .ConfigureAwait(false);

        if (entry.Variant is not null
            && entry.Variant
            != ScimProvisioningSelection.Variant(
                type,
                current,
                Project(type, current, entry.Supplied, AllowsNativeCredentials(current), _include, _exclude),
                "application/scim+json"))
        {
            throw Unavailable();
        }

        if (document is null)
        {
            return transportStillQualified;
        }

        foreach (var (schema, attribute) in ScimNativeCredentialFields.Present(type, document))
        {
            transportStillQualified ??= await transportQualifiedAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!AllowsNativeCredentials(current)
                || !transportStillQualified.Value
                || document[ScimAttributeNames.Id]
                    ?.GetValue<string>() is not { } id
                || context
                    .Services
                    .GetService<IScimRepresentationDisclosure>()
                    ?.CanReleaseNativeCredential(current.Scope, type, id, schema, attribute)
                != true)
            {
                throw Unavailable();
            }
        }

        return transportStillQualified;
    }

    internal bool AllowsNativeCredentials(
        ScimProvisioningAccess access
    ) => _secureTransport && access is { AllowDirectBulkCredentials: true, DisclosureRevision: not null };

    internal static ScimResourceProjection Project(
        ScimResourceTypeDefinition type,
        ScimProvisioningAccess access,
        IEnumerable<string> supplied,
        bool allowsNativeCredentials = false,
        string[]? include = null,
        string[]? exclude = null
    ) => new(
        type,
        access.CanReadSchema,
        (schema, field) => access.CanReadField(schema, field)
            && access.Scope.AllowsEnrollmentField(schema, field)
            && (allowsNativeCredentials || !ScimNativeCredentialFields.IsNative(type, schema, field)),
        include,
        exclude,
        supplied);

    private static ScimProtocolException Unavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The authorization changed before the Bulk response could be released.");

    private sealed record Entry(
        ScimResourceTypeDefinition Type,
        string Method,
        string? Id,
        ScimProvisioningAccess Access,
        ImmutableArray<string> Supplied,
        string? Variant
    );
}
