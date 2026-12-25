namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Executes authorized identity searches on the configured relational host store.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class EfScimIdentitySearch<TContext> : IScimIdentitySearch, IScimMultiResourceSearch
    where TContext : DbContext
{
    private readonly IScimPasswordCandidateAdmission? _candidateAdmission;
    private readonly TContext _context;
    private readonly ScimDeviceCredentialStore? _devices;
    private readonly IScimUserNamePreparation _names;
    private ScimAccessTrail? _trail;

    // WHY: These overloads are the published constructor contract; optional parameters would alter it.
    // ReSharper disable once IntroduceOptionalParameters.Global
    /// <summary>Creates a search that returns no device credential and refuses password comparison.</summary>
    /// <param name="context">The context of the SCIM store.</param>
    /// <param name="names">Prepares user names for comparison.</param>
    public EfScimIdentitySearch(
        TContext context,
        IScimUserNamePreparation names
    ) : this(context, names, null, null) { }

    // WHY: These overloads are the published constructor contract; optional parameters would alter it.
    // ReSharper disable once IntroduceOptionalParameters.Global
    /// <summary>
    ///     Creates a search service that denies password comparison without an explicit candidate coordinator.
    /// </summary>
    public EfScimIdentitySearch(
        TContext context,
        IScimUserNamePreparation names,
        ScimDeviceCredentialStore? devices
    ) : this(context, names, devices, null) { }

    /// <summary>Creates the search with every optional service.</summary>
    /// <param name="context">The context of the SCIM store.</param>
    /// <param name="names">Prepares user names for comparison.</param>
    /// <param name="devices">Discloses returnable device credentials. Without it a result contains none.</param>
    /// <param name="candidateAdmission">
    ///     Limits the password candidates that a search may test. Without it a search on a password is refused.
    /// </param>
    public EfScimIdentitySearch(
        TContext context,
        IScimUserNamePreparation names,
        ScimDeviceCredentialStore? devices,
        IScimPasswordCandidateAdmission? candidateAdmission
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(names);
        _context = context;
        _names = names;
        _devices = devices;
        _candidateAdmission = candidateAdmission;
    }

    /// <inheritdoc />
    public Task<ScimIdentityPage> SearchAsync(
        ScimIdentitySearchRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        return ObserveAsync([request], false, cancellationToken);
    }

    /// <inheritdoc />
    public Task<ScimIdentityPage> SearchAsync(
        IReadOnlyList<ScimIdentitySearchRequest> requests,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(requests);

        return ObserveAsync(requests, true, cancellationToken);
    }

    /// <summary>
    ///     Reports missing prerequisites for password equality in this store without performing a search or consuming
    ///     admission capacity.
    /// </summary>
    public ImmutableArray<ScimPasswordSearchPrerequisite> FindMissingPasswordSearchPrerequisites()
        => ScimPasswordComparisonReadiness
            .Missing(_candidateAdmission is not null)
            .Select(item => (ScimPasswordSearchPrerequisite)item)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToImmutableArray();

    internal static EfScimIdentitySearch<TContext> Create(
        IServiceProvider services
    )
    {
        var search = ActivatorUtilities.CreateInstance<EfScimIdentitySearch<TContext>>(services);
        search._trail = ScimAccessTrail.Of(services);

        return search;
    }

    /// <summary>
    ///     Runs a search of the host and records it for the access audit. A search that serves a request or a file run
    ///     belongs to that access and is not recorded again.
    /// </summary>
    private Task<ScimIdentityPage> ObserveAsync(
        IReadOnlyList<ScimIdentitySearchRequest> requests,
        bool multiple,
        CancellationToken cancellationToken
    )
    {
        if (requests.Count == 0
            || _trail is not { IsActive: true } trail)
        {
            return SearchCoreAsync(requests, multiple, cancellationToken);
        }

        var call = new ScimAccessCall(ScimAccessOrigin.Local, Guid.NewGuid(), ScimAccessOperations.Search, false);

        return trail.ObserveAsync(
            call,
            EvidenceOf(requests),
            () => SearchCoreAsync(requests, multiple, cancellationToken),
            cancellationToken);
    }

    // WHY: Searches of several types can carry different contexts. Naming one of them would attribute the access to a
    // context that did not serve all of it.
    private static ScimAccessEvidence EvidenceOf(
        IReadOnlyList<ScimIdentitySearchRequest> requests
    )
    {
        var first = requests[0].Scope;

        return requests.All(request => request.Scope.TenantId == first.TenantId
            && request.Scope.SourceId == first.SourceId
            && request.Scope.ActorId == first.ActorId)
            ? ScimAccessEvidence.Of(first)
            : new ScimAccessEvidence();
    }

    private static ScimIdentitySearchRequest IntersectScope(
        ScimIdentitySearchRequest request
    )
    {
        var scope = request
            .Scope
            .WithSchemaReadPolicy(request.CanReadSchema ?? (schema => schema == request.ResourceType.BaseSchema.Id))
            .WithReadPolicy(request.CanReadField);

        if (request.ManagerDisplayTargets is { } targets)
        {
            scope = scope.WithManagerDisplayAccess((_, id, _)
                => Task.FromResult(targets.AllowedIds?.Contains(id) ?? true));
        }

        return request with
        {
            Scope = scope,
            CanReadSchema = scope.CanReadSchema,
            CanReadField = scope.CanReadField,
        };
    }

    private async Task<ScimIdentityPage> SearchCoreAsync(
        IReadOnlyList<ScimIdentitySearchRequest> requests,
        bool multiple,
        CancellationToken cancellationToken
    )
    {
        using var measurement = new ScimSearchMeasurement(multiple);
        cancellationToken.ThrowIfCancellationRequested();
        _context
            .GetService<ScimCreateSession>()
            .ThrowIfQuarantined();

        if (requests.Count == 0)
        {
            throw new ArgumentException("At least one authorized collection is required.", nameof(requests));
        }

        requests = requests
            .Select(IntersectScope)
            .ToArray();

        var request = requests[0];
        var branches = ScimSearchBranches.Expand(requests);
        var byBranch = branches.ToDictionary(item => item.Key, item => item.Request, StringComparer.Ordinal);
        ValidateRequests(request, requests);
        var disclosureRevisions = _devices is null
            ? null
            : requests
                .Select(item => _devices.GetRevision(item.Scope, item.ResourceType))
                .ToArray();

        var occurrences = requests.Max(item => ScimPasswordCandidates.Count(item.Filter, item.ResourceType));
        if (occurrences > 0)
        {
            if (_candidateAdmission is null)
            {
                ScimPasswordSearchLog.Denied(_context, request.Scope, occurrences);
                throw ScimPasswordCandidates.Unsupported();
            }

            await _candidateAdmission
                .AdmitLocalSearchAsync(ComparisonScopes(requests), occurrences, cancellationToken)
                .ConfigureAwait(false);

            throw ScimPasswordCandidates.Unsupported();
        }

        var run = new ScimIdentitySearchRun(
            _context,
            _names,
            _devices,
            requests,
            branches,
            byBranch,
            multiple);

        run.ConfigureSorts();
        var query = run.ComposeQuery();
        var response = RequiresOwnTransaction(_context.Database)
            ? await ScimStoreExecution
                .ReadAsync(
                    _context,
                    ScimRowLocking.StoreIsolation(_context),
                    readCancellationToken => run.ReadPageAsync(query, readCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false)
            : await run
                .ReadPageAsync(query, cancellationToken)
                .ConfigureAwait(false);

        if (_devices is not null
            && disclosureRevisions is not null)
        {
            RequireUnchangedDisclosure(_devices, requests, disclosureRevisions);
        }

        return response;
    }

    private static void ValidateRequests(
        ScimIdentitySearchRequest request,
        IReadOnlyList<ScimIdentitySearchRequest> requests
    )
    {
        if (request.Count < 0
            || request.StartIndex < 1
            || (request.After is not null && request.StartIndex != 1)
            || request is { Backward: true, After: null })
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "The requested search range is invalid.");
        }

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < requests.Count; index++)
        {
            var item = requests[index];
            if (!SharesPagination(item, request))
            {
                throw new ArgumentException(
                    "A root search must use one scope and one pagination contract.",
                    nameof(requests));
            }

            var schema = item.ResourceType.BaseSchema.Id;
            if (!(item.CanReadSchema?.Invoke(schema) ?? true)
                || !item.CanReadField(schema, ScimAttributeNames.Id)
                || !item.CanReadField(schema, ScimAttributeNames.Schemas))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Forbidden,
                    null,
                    "The search requires access to the resource identity.");
            }
        }
    }

    private static bool SharesPagination(
        ScimIdentitySearchRequest item,
        ScimIdentitySearchRequest request
    ) => item.Scope.EntraConnectionId == request.Scope.EntraConnectionId
        && item.Scope.TenantId == request.Scope.TenantId
        && item.Scope.SourceId == request.Scope.SourceId
        && item.Scope.ActorId == request.Scope.ActorId
        && item.Filter == request.Filter
        && item.Descending == request.Descending
        && item.SortBy == request.SortBy
        && item.Count == request.Count
        && item.MaximumMatchingResources == request.MaximumMatchingResources
        && item.Estimator?.ContractId == request.Estimator?.ContractId
        && item.IncludeTotal == request.IncludeTotal
        && item.StartIndex == request.StartIndex
        && item.After == request.After
        && item.Backward == request.Backward;

    private static ImmutableArray<ScimProvisioningScope> ComparisonScopes(
        IReadOnlyList<ScimIdentitySearchRequest> requests
    ) => requests
        .Where(item => item.ResourceType.BaseSchema.Id == ScimIdentitySchemas.User.Id)
        .Select(item => item.Scope)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToImmutableArray();

    /// <summary>
    /// Rejects host transactions that cannot hold one consistent page and reports whether the search must open its
    /// own serializable transaction.
    /// </summary>
    private static bool RequiresOwnTransaction(
        DatabaseFacade database
    )
    {
        var local = database.CurrentTransaction;
        var enlisted = database.GetEnlistedTransaction();
        var ambient = Transaction.Current;
        if (ambient is not null
            && local is null
            && enlisted != ambient)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "A shared ambient search requires the context to be explicitly enlisted.");
        }

        var repeatableSnapshot =
            database.ProviderName is "Doka.EntityFrameworkCore.MySql" or "Npgsql.EntityFrameworkCore.PostgreSQL";

        var localLevel = local?.GetDbTransaction()
            .IsolationLevel;

        var sharedLevel = enlisted?.IsolationLevel;
        if ((localLevel.HasValue
                && localLevel is not (DbIsolationLevel.Serializable or DbIsolationLevel.Snapshot)
                && !(repeatableSnapshot && localLevel == DbIsolationLevel.RepeatableRead))
            || (sharedLevel.HasValue
                && sharedLevel is not (IsolationLevel.Serializable or IsolationLevel.Snapshot)
                && !(repeatableSnapshot && sharedLevel == IsolationLevel.RepeatableRead)))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The active transaction cannot guarantee a consistent search page.");
        }

        return local is null && enlisted is null;
    }

    private static void RequireUnchangedDisclosure(
        ScimDeviceCredentialStore devices,
        IReadOnlyList<ScimIdentitySearchRequest> requests,
        string?[] disclosureRevisions
    )
    {
        for (var index = 0; index < requests.Count; index++)
        {
            var item = requests[index];
            if (disclosureRevisions[index] != devices.GetRevision(item.Scope, item.ResourceType))
            {
                throw requests[0].After is null
                    ? new ScimProtocolException(
                        ScimHttpStatusCodes.ServiceUnavailable,
                        null,
                        "The disclosure policy changed during the search.")
                    : new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.InvalidCursor,
                        "The continuation is invalid.");
            }
        }
    }
}
