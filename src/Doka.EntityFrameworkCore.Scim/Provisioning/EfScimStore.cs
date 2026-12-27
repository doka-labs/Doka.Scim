namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Persists source-scoped resources of every registered type in the host context and commits each write together
///     with the effects of the host's mappings.
/// </summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed partial class EfScimStore<TContext> : IScimResourceStore, IScimResourceService, IScimSubjectCreationStore,
    IScimSubjectRedirectStore, IScimBulkCycleStore
    where TContext : DbContext
{
    private readonly IScimReadOnlyAttributeGenerator<TContext>[] _attributeGenerators;
    private readonly TimeProvider _clock;
    private readonly TContext _context;
    private readonly ScimCredentialProcessor _credentials;
    private readonly ScimDeviceCredentialStore _devices;

    private readonly IScimEntraProfileAuthority? _entraAuthority;
    private readonly ScimJournalPolicy _journalPolicy;
    private readonly IScimCreateMapping<TContext>[] _mappings;
    private readonly IScimMembershipMapping<TContext>[] _membershipMappings;
    private readonly IScimUserNamePreparation _names;
    private readonly ScimCustomCredentialStore _private;

    private readonly IScimPublicationPreparer[] _publishers;
    private readonly IScimResourceMapping<TContext>[] _resourceMappings;

    private IScimProtectedPatchSelectorAuthority? _protectedPatchSelectors;

    /// <summary>
    ///     Uses the shared host context, SCIM user name preparation, server clock and registered creation mappings.
    /// </summary>
    public EfScimStore(
        TContext context,
        IScimUserNamePreparation names,
        TimeProvider clock,
        IEnumerable<IScimCreateMapping<TContext>> mappings,
        IEnumerable<IScimResourceMapping<TContext>>? resourceMappings = null,
        IEnumerable<IScimMembershipMapping<TContext>>? membershipMappings = null,
        ScimCredentialProcessor? credentials = null,
        ScimJournalPolicy? journalPolicy = null,
        ScimDeviceCredentialStore? devices = null,
        IEnumerable<IScimPublicationPreparer>? publishers = null,
        IScimCustomAttributeProtection? customProtection = null,
        IScimPrivateUniquenessAuthority? privateUniqueness = null,
        IScimEntraProfileAuthority? entraAuthority = null,
        IEnumerable<IScimReadOnlyAttributeGenerator<TContext>>? attributeGenerators = null,
        IDataProtectionProvider? dataProtection = null
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        JournalProtection = new ScimJournalProtection(dataProtection);
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(mappings);
        _entraAuthority = entraAuthority;
        _context = context;
        _names = names;
        _clock = clock;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        _mappings = mappings.ToArray();
        _resourceMappings = resourceMappings?.ToArray() ?? [];
        _membershipMappings = membershipMappings?.ToArray() ?? [];
        _credentials = credentials ?? ScimCredentialProcessor.Unconfigured;
        _journalPolicy = journalPolicy ?? new ScimJournalPolicy();
        _attributeGenerators = attributeGenerators?.ToArray() ?? [];
        _publishers = publishers
                ?.Where(publisher => publisher.IsActive)
                .ToArray()
            ?? [];

        _private = new ScimCustomCredentialStore(customProtection, privateUniqueness);
        _devices = devices ?? ScimDeviceCredentialStore.Unconfigured;
    }

    /// <summary>
    ///     Grants comparisons on never-returned fields for a manually constructed store. Dependency injection resolves
    ///     the registered authority.
    /// </summary>
    public IScimProtectedPatchSelectorAuthority? ProtectedPatchSelectorAuthority
    {
        get => _protectedPatchSelectors;
        init => _protectedPatchSelectors = value;
    }

    internal TContext Context => _context;

    internal TimeProvider Clock => _clock;

    internal ScimResourceIdAllocator IdAllocator { get; private set; } = ScimResourceIdAllocator.Default;

    internal ScimJournalProtection JournalProtection { get; }

    /// <inheritdoc />
    public async Task<ScimStoredResource> CreateUserAsync(
        ScimProvisioningScope scope,
        ScimUserCreate request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);
        var type = ScimIdentityResourceTypes.User;
        var body = new JsonObject
        {
            [ScimAttributeNames.Schemas] = new JsonArray(type.BaseSchema.Id),
            [ScimAttributeNames.UserName] = request.UserName,
        };

        if (request.ExternalId is not null)
        {
            body[ScimAttributeNames.ExternalId] = request.ExternalId;
        }

        if (request.DisplayName is not null)
        {
            body[ScimAttributeNames.DisplayName] = request.DisplayName;
        }

        if (request.Active.HasValue)
        {
            body[ScimAttributeNames.Active] = request.Active;
        }

        return await ObserveAsync(
                scope,
                ScimHttpMethods.Post,
                observed => CreateIdentityAsync(observed, type, body, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ScimStoredResource> CreateGroupAsync(
        ScimProvisioningScope scope,
        ScimGroupCreate request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(request);
        var type = ScimIdentityResourceTypes.Group;
        var body = new JsonObject
        {
            [ScimAttributeNames.Schemas] = new JsonArray(type.BaseSchema.Id),
            [ScimAttributeNames.DisplayName] = request.DisplayName,
        };

        if (request.ExternalId is not null)
        {
            body[ScimAttributeNames.ExternalId] = request.ExternalId;
        }

        return await ObserveAsync(
                scope,
                ScimHttpMethods.Post,
                observed => CreateIdentityAsync(observed, type, body, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<ScimStoredResource?> GetUserAsync(
        ScimProvisioningScope scope,
        string id,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(id);

        return ObserveAsync(
            scope,
            ScimHttpMethods.Get,
            observed => ReadIdentityAsync(observed, id, ScimIdentityResourceTypes.User, cancellationToken),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ScimStoredResource?> GetGroupAsync(
        ScimProvisioningScope scope,
        string id,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(id);

        return ObserveAsync(
            scope,
            ScimHttpMethods.Get,
            observed => ReadIdentityAsync(observed, id, ScimIdentityResourceTypes.Group, cancellationToken),
            cancellationToken);
    }

    internal static EfScimStore<TContext> Create(
        IServiceProvider services
    )
    {
        var store = ActivatorUtilities.CreateInstance<EfScimStore<TContext>>(services);
        store._protectedPatchSelectors = services.GetService<IScimProtectedPatchSelectorAuthority>();
        store._trail = ScimAccessTrail.Of(services);
        store._carrierKeys = services.GetService<IScimIndexKeyProtection>();
        store.IdAllocator = services.GetService<ScimResourceIdAllocator>() ?? ScimResourceIdAllocator.Default;

        return store;
    }

    private Task<ScimStoredResource> CreateIdentityAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition standard,
        JsonObject body,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        var type = scope.ResolveCompactType(standard);
        if (!CanReadReceipt(scope, type))
        {
            throw ReceiptDenied();
        }

        return CreateResourceAsync(
            scope,
            type,
            Bind(body, type),
            null,
            (snapshot, reader) => CompactResult(reader, type, ToStoredResource(snapshot)) ?? throw ReceiptDenied(),
            true,
            cancellationToken);
    }

    private static ScimProtocolException ReceiptDenied() => new(
        ScimHttpStatusCodes.Forbidden,
        null,
        "Access to the required identity result fields is denied.");

    private Task<ScimStoredResource?> ReadIdentityAsync(
        ScimProvisioningScope scope,
        string id,
        ScimResourceTypeDefinition standard,
        CancellationToken cancellationToken
    )
    {
        if ((scope.EntraConnectionId is null && scope.ServiceBase is null)
            || _context.Database.CurrentTransaction is not null)
        {
            return ReadStoredIdentityAsync(scope, id, standard, cancellationToken);
        }

        return ScimStoreExecution.ReadAsync(
            _context,
            ScimRowLocking.StoreIsolation(_context),
            readCancellationToken => ReadStoredIdentityAsync(scope, id, standard, readCancellationToken),
            cancellationToken);
    }

    private async Task<ScimStoredResource?> ReadStoredIdentityAsync(
        ScimProvisioningScope scope,
        string id,
        ScimResourceTypeDefinition standard,
        CancellationToken cancellationToken
    )
    {
        var resources = Resources(scope, id);
        var type = scope.ResolveCompactType(standard);
        await ScimEntraBindingState
            .RequireRequestedAsync(_context, scope, cancellationToken)
            .ConfigureAwait(false);

        await ScimReferenceSource
            .EnsureAsync(_context, scope, null, cancellationToken)
            .ConfigureAwait(false);

        var query = IsUser(type)
            ? from identity in resources
            join user in _context
                .Set<ScimUser>()
                .AsNoTracking() on identity.StorageKey equals user.StorageKey
            select new
            {
                Identity = identity,
                Name = (string?)user.UserName,
                user.Active,
            }
            : from identity in resources
            join membership in _context
                .Set<ScimGroup>()
                .AsNoTracking() on identity.StorageKey equals membership.StorageKey
            select new
            {
                Identity = identity,
                Name = (string?)null,
                Active = (bool?)null,
            };

        var row = await query
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        ScimStoredResource? result = null;
        if (row is not null
            && MatchesIdentity(row.Identity, scope, id, type))
        {
            result = CompactResult(scope, type, ToResource(row.Identity, row.Name, row.Active));
            if (result is null
                && scope.DiscloseObjectDenial)
            {
                throw new ScimProtocolException(ScimHttpStatusCodes.Forbidden, null, "Resource access denied.");
            }
        }

        return result;
    }

    private static bool CanReadReceipt(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    )
    {
        bool Read(
            string path
        ) => scope.CanReadField(type.BaseSchema.Id, path);

        return Read(ScimAttributeNames.Id)
            && Read(ScimAttributeNames.Meta)
            && Read(ScimAttributePaths.MetaResourceType)
            && Read(ScimAttributePaths.MetaCreated)
            && Read(ScimAttributePaths.MetaLastModified)
            && Read(ScimAttributePaths.MetaVersion);
    }

    private static ScimStoredResource? CompactResult(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimStoredResource resource
    )
    {
        if (!CanReadReceipt(scope, type))
        {
            return null;
        }

        bool CanRead(
            string path
        ) => scope.CanReadField(type.BaseSchema.Id, path);

        return resource with
        {
            UserName = resource.UserName is not null && CanRead(ScimAttributeNames.UserName)
                ? resource.UserName
                : null,
            Active = resource.Active is not null && CanRead(ScimAttributeNames.Active)
                ? resource.Active
                : null,
            ExternalId = resource.ExternalId is not null && CanRead(ScimAttributeNames.ExternalId)
                ? resource.ExternalId
                : null,
            DisplayName = resource.DisplayName is not null && CanRead(ScimAttributeNames.DisplayName)
                ? ScimResourceProjection.ReturnedDisplayName(type.BaseSchema.Id, resource.DisplayName)
                : null,
        };
    }
}
