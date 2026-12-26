namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimManagedProfileMapping<TContext, TTarget> : IScimManagedProfile<TContext>
    where TContext : DbContext
    where TTarget : class
{
    private readonly string _fingerprint;

    private readonly HashSet<string> _managerFields;

    private readonly ScimManagedProfile<TTarget> _profile;

    public ScimManagedProfileMapping(
        ScimManagedProfile<TTarget> profile
    )
    {
        _profile = profile;
        _fingerprint = Convert.ToHexString(
            SHA256.HashData(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        profile.Projection.MappingId,
                        profile.Projection.Generation,
                        ResourceType = profile.Projection.ResourceType.Name,
                        BaseSchema = profile.Projection.ResourceType.BaseSchema.Id,
                        profile.Projection.ResourceType.Endpoint,
                        Rules = profile
                            .Owners
                            .OrderBy(o => o.Destination, StringComparer.Ordinal)
                            .Select(o => (Owner: o, Field: profile.Projection.Find(o.Destination)))
                            .Select(o => new
                            {
                                o.Owner.Destination,
                                o.Owner.ClearOnRelease,
                                o.Field.KeepOnRemoval,
                                o.Field.HasLocalOverride,
                                o.Field.Source.Root,
                                Child = o.Field.Source.CollectionChild
                                    ? o.Field.Source.Child + "[]"
                                    : o.Field.Source.Child,
                                Resolver = o.Owner.Resolve is not null,
                                Sources = o.Owner.Sources.Order(StringComparer.Ordinal),
                                Attributes = profile
                                    .Projection
                                    .RequiredAttributes(o.Owner.Destination)
                                    .Select(p => new
                                    {
                                        p.SchemaId,
                                        p.Path,
                                    })
                                    .OrderBy(p => p.SchemaId, StringComparer.Ordinal)
                                    .ThenBy(p => p.Path, StringComparer.Ordinal),
                            }),
                    })));

        _managerFields = profile
            .Projection
            .Destinations
            .Where(name => ScimProfileManagerDisplay.Selects(profile.Projection, name))
            .ToHashSet(StringComparer.Ordinal);
    }

    public string Tenant => _profile.Tenant;
    public string Target => _profile.Target;
    public long Generation => _profile.Generation;
    public string MappingId => _profile.Projection.MappingId;

    public void Validate(
        string destination,
        JsonElement value
    ) => _profile.Projection.ValidateComputed(destination, value);

    public bool CanOverride(
        string destination
    ) => _profile.Owners.Any(owner => owner.Destination == destination);

    public bool Releases(
        string source
    ) => _profile.Owners.Any(owner => owner.Sources.Contains(source, StringComparer.Ordinal));

    public async Task<IReadOnlyList<ScimProfileFieldEffect>> ComputeAsync(
        TContext db,
        ScimProvisioningScope scope,
        ScimAccountRecord account,
        IEnumerable<ScimAccountLink> links,
        ScimResourceSnapshot? incoming,
        string? changedOverride,
        bool preview,
        DateTimeOffset now,
        IScimProfileManagerAccess? managerAccess,
        CancellationToken cancellationToken
    )
    {
        // WHY: The scope can belong to a linked tenant of the account policy; the account record keeps the home
        // tenant of the profile.
        if (account.Tenant != Tenant
            || account.Target != Target
            || account.Generation > Generation)
        {
            throw new InvalidOperationException("The selected profile generation is outside this account scope.");
        }

        List<ProfileSnapshot> snapshots = [];
        var type = _profile.Projection.ResourceType;
        var recipient = new ScimProfileManagerRecipient(
            MappingId,
            _profile.Projection.Generation,
            Target,
            Generation,
            new ScimAccountIdentity(account.Account, account.Incarnation));

        foreach (var link in links
            .Where(l => l is { Deleted: false, Detached: false } && Releases(l.Source))
            .OrderBy(l => l.Source, StringComparer.Ordinal)
            .ThenBy(l => l.UserId, StringComparer.Ordinal))
        {
            var current = IncomingFor(link, scope, incoming);
            var stored = await ReadSourceRecordAsync(
                    db,
                    link.SubjectKey,
                    tracked: current is not null,
                    cancellationToken)
                .ConfigureAwait(false);

            if (stored is null
                || !IsCurrentProfileSource(stored, link))
            {
                throw new InvalidOperationException("The authorized profile source binding is stale.");
            }

            if (!HasRegisteredSchema(stored, type))
            {
                throw new InvalidOperationException("The registered profile schema differs from the stored resource.");
            }

            var metadata = stored;
            if (!type.MatchesCollection(metadata.ResourceType, metadata.ResourceEndpoint, metadata.BaseSchemaId))
            {
                continue;
            }

            var ownersForLink = _profile
                .Owners
                .Where(owner => owner.Sources.Contains(link.Source, StringComparer.Ordinal))
                .ToArray();

            var needsManager = _managerFields.Count != 0
                && ownersForLink.Any(owner => _managerFields.Contains(owner.Destination));

            var source = new ProfileSource(
                db,
                scope,
                recipient,
                link,
                type,
                needsManager,
                managerAccess);

            if (current is not null)
            {
                snapshots.Add(
                    await ReadSnapshotAsync(source, current.Resource, current.Revision, cancellationToken)
                        .ConfigureAwait(false));

                continue;
            }

            snapshots.Add(
                await ReadStoredSnapshotAsync(source, ownersForLink, metadata, cancellationToken)
                    .ConfigureAwait(false));
        }

        await db
            .Set<ScimManagedProfileField>()
            .AsTracking()
            .Where(row => row.AccountId == account.Id)
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        return ComputeEffects(db, account, snapshots, changedOverride, preview, now);
    }

    /// <summary>Reads the stored attributes and columns the owners of one linked source need and returns its
    /// snapshot.</summary>
    private async Task<ProfileSnapshot> ReadStoredSnapshotAsync(
        ProfileSource source,
        ScimProfileOwner[] ownersForLink,
        ScimResourceRecord metadata,
        CancellationToken cancellationToken
    )
    {
        var db = source.Db;
        var link = source.Link;
        var type = source.Type;
        var readsManager = source is { NeedsManager: true, ManagerAccess: not null };
        var paths = RequiredPaths(ownersForLink, readsManager);
        var keys = paths
            .Select(path => ScimIdentityReservation.KeyFor(type.Name, path.SchemaId, path.Path))
            .ToArray();

        var records = db
            .Set<ScimAttributeRecord>()
            .AsNoTracking()
            .Where(row => row.StorageKey == link.SubjectKey && keys.Contains(row.FieldKey))
            .OrderBy(row => row.NodeNumber)
            .AsAsyncEnumerable();

        var json = await ScimAttributeRepository
                .ReadBodyAsync(type, records, cancellationToken)
                .ConfigureAwait(false)
            ?? ScimAttributeRepository.EmptyBody(type);

        if (paths.Contains((type.BaseSchema.Id, ScimAttributeNames.Id)))
        {
            json[ScimAttributeNames.Id] = link.UserId;
        }

        if (paths.Contains((type.BaseSchema.Id, ScimAttributeNames.UserName)))
        {
            json[ScimAttributeNames.UserName] = await db
                .Set<ScimUser>()
                .Where(user => user.StorageKey == link.SubjectKey)
                .Select(user => user.UserName)
                .SingleAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        AddStoredColumns(json, metadata, paths, type, readsManager);

        return await ReadSnapshotAsync(
                source,
                EfScimStore<TContext>.Snapshot(json, metadata)
                    .Resource,
                metadata.Revision,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static ScimResourceSnapshot? IncomingFor(
        ScimAccountLink link,
        ScimProvisioningScope scope,
        ScimResourceSnapshot? incoming
    ) => link.Tenant == scope.TenantId
        && link.Source == scope.SourceId
        && incoming is not null
        && incoming
            .Resource
            .GetProperty(ScimAttributeNames.Id)
            .GetString()
        == link.UserId
            ? incoming
            : null;

    private static async Task<ScimResourceRecord?> ReadSourceRecordAsync(
        TContext db,
        string subjectKey,
        bool tracked,
        CancellationToken cancellationToken
    ) => tracked
        ? await db
            .Set<ScimResourceRecord>()
            .FindAsync([subjectKey], cancellationToken)
            .ConfigureAwait(false)
        : await db
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .SingleOrDefaultAsync(row => row.StorageKey == subjectKey, cancellationToken)
            .ConfigureAwait(false);

    private static bool IsCurrentProfileSource(
        ScimResourceRecord metadata,
        ScimAccountLink link
    ) => metadata.TenantId == link.Tenant && metadata.SourceId == link.Source && metadata.Id == link.UserId;

    private static bool HasRegisteredSchema(
        ScimResourceRecord metadata,
        ScimResourceTypeDefinition type
    ) => metadata.ResourceType != type.Name || metadata.BaseSchemaId == type.BaseSchema.Id;

    private HashSet<(string SchemaId, string Path)> RequiredPaths(
        ScimProfileOwner[] owners,
        bool readsManager
    )
    {
        var paths = owners
            .SelectMany(o => _profile.Projection.RequiredAttributes(o.Destination))
            .ToHashSet();

        if (readsManager)
        {
            paths.Add((ScimIdentitySchemas.EnterpriseUser.Id, ScimAttributePaths.ManagerValue));
            paths.Add((ScimIdentitySchemas.EnterpriseUser.Id, ScimAttributePaths.ManagerRef));
        }

        return paths;
    }

    private static void AddStoredColumns(
        JsonObject json,
        ScimResourceRecord metadata,
        HashSet<(string SchemaId, string Path)> paths,
        ScimResourceTypeDefinition type,
        bool readsManager
    )
    {
        if (paths.Contains((type.BaseSchema.Id, ScimAttributeNames.ExternalId))
            && metadata.ExternalId is not null)
        {
            json[ScimAttributeNames.ExternalId] = metadata.ExternalId;
        }

        if ((readsManager || paths.Contains((type.BaseSchema.Id, ScimAttributeNames.DisplayName)))
            && metadata.DisplayName is not null)
        {
            json[ScimAttributeNames.DisplayName] = metadata.DisplayName;
        }
    }

    private static async Task<ProfileSnapshot> ReadSnapshotAsync(
        ProfileSource source,
        JsonElement document,
        long revision,
        CancellationToken cancellationToken
    )
    {
        var selected = source.NeedsManager
            ? await ScimProfileManagerDisplay
                .ReadAsync(
                    source.Db,
                    source.Scope,
                    source.Recipient,
                    source.Link.Source,
                    source.Type,
                    document,
                    source.ManagerAccess,
                    cancellationToken)
                .ConfigureAwait(false)
            : document;

        return new ProfileSnapshot(source.Link, document, selected, revision);
    }

    /// <summary>One released source resource with its manager-enriched view for manager display fields.</summary>
    private readonly record struct ProfileSnapshot(
        ScimAccountLink Link,
        JsonElement Resource,
        JsonElement WithManager,
        long Revision
    );

    /// <summary>The context one linked source resource is read in for a profile computation.</summary>
    private sealed record ProfileSource(
        TContext Db,
        ScimProvisioningScope Scope,
        ScimProfileManagerRecipient Recipient,
        ScimAccountLink Link,
        ScimResourceTypeDefinition Type,
        bool NeedsManager,
        IScimProfileManagerAccess? ManagerAccess
    );
}
