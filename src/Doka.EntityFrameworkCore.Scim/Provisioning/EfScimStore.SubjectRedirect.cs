namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    /// <inheritdoc />
    public Task<ScimResourceSnapshot> CreateForSubjectAsync(
        ScimProvisioningScope scope,
        string subjectKey,
        ScimResourceTypeDefinition type,
        ScimResourceInput input,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectKey);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(input);
        ScimGrantedSnapshot.RequireIdentity(scope, type);

        return CreateResourceAsync(
            scope,
            type,
            input,
            ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, subjectKey),
            (snapshot, reader) => ScimGrantedSnapshot.Project(snapshot, reader, type),
            true,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<string?> FindSubjectResourceIdAsync(
        ScimProvisioningScope scope,
        string subjectKey,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectKey);
        _context
            .GetService<ScimCreateSession>()
            .ThrowIfQuarantined();

        if (!scope.CanReadField(type.BaseSchema.Id, ScimAttributeNames.Id))
        {
            return null;
        }

        if ((scope.EntraConnectionId is null && scope.ServiceBase is null)
            || _context.Database.CurrentTransaction is not null)
        {
            return await FindSubjectOwnerAsync(scope, subjectKey, type, cancellationToken)
                .ConfigureAwait(false);
        }

        return await ScimStoreExecution
            .ReadAsync(
                _context,
                ScimRowLocking.StoreIsolation(_context),
                readCancellationToken => FindSubjectOwnerAsync(scope, subjectKey, type, readCancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    async Task<bool> IScimSubjectRedirectStore.CanRedirectAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        string method,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var mode = method switch
        {
            ScimHttpMethods.Get or ScimHttpMethods.Head => ScimDeviceAccessMode.Read,
            ScimHttpMethods.Put => ScimDeviceAccessMode.Replace,
            ScimHttpMethods.Patch => ScimDeviceAccessMode.Patch,
            ScimHttpMethods.Delete => ScimDeviceAccessMode.Delete,
            _ => throw new ArgumentOutOfRangeException(nameof(method)),
        };

        _context
            .GetService<ScimCreateSession>()
            .ThrowIfQuarantined();

        return _context.Database.CurrentTransaction is null
            ? await ScimStoreExecution
                .ReadAsync(_context, ScimRowLocking.StoreIsolation(_context), CanReadAsync, cancellationToken)
                .ConfigureAwait(false)
            : await CanReadAsync(cancellationToken)
                .ConfigureAwait(false);

        async Task<bool> CanReadAsync(
            CancellationToken readCancellationToken
        )
        {
            await ScimReferenceSource
                .EnsureAsync(_context, scope, null, readCancellationToken)
                .ConfigureAwait(false);

            var resource = await CurrentRowAsync(scope, type, id, mode, readCancellationToken)
                .ConfigureAwait(false);

            return resource is not null;
        }
    }

    private async Task<string?> FindSubjectOwnerAsync(
        ScimProvisioningScope scope,
        string subjectKey,
        ScimResourceTypeDefinition type,
        CancellationToken cancellationToken
    )
    {
        await ScimEntraBindingState
            .RequireRequestedAsync(_context, scope, cancellationToken)
            .ConfigureAwait(false);

        await ScimReferenceSource
            .EnsureAsync(_context, scope, null, cancellationToken)
            .ConfigureAwait(false);

        var digest = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, subjectKey);
        var owners = _context
            .Set<ScimResourceRecord>()
            .AsNoTracking();

        if (ScimDeviceGrants.Applies(type))
        {
            var allowed = ScimDeviceGrants.Allowed(_context, scope, ScimDeviceAccessMode.Read);
            owners = owners.Where(owner => allowed.Contains(owner.StorageKey));
        }

        var row = await (from claim in _context
                    .Set<ScimSubjectBindingRecord>()
                    .AsNoTracking()
                join owner in owners on claim.StorageKey equals owner.StorageKey
                where claim.SubjectDigest == digest
                select new
                {
                    owner.Id,
                    owner.TenantId,
                    owner.SourceId,
                    owner.ResourceType,
                    owner.BaseSchemaId,
                    owner.ResourceEndpoint,
                })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        string? result = null;
        if (row is not null
            && row.TenantId == scope.TenantId
            && row.SourceId == scope.SourceId
            && row.ResourceType == type.Name
            && row.BaseSchemaId == type.BaseSchema.Id)
        {
            if (row.ResourceEndpoint != type.Endpoint)
            {
                throw ScimReferenceSource.EndpointMismatch();
            }

            result = row.Id;
        }

        return result;
    }
}
