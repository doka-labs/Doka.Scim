namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private async Task<(ScimResourceRecord Row, ScimResourceSnapshot Snapshot)> RequiredAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimWriteGuard? guard,
        ScimDeviceAccessMode? mode,
        CancellationToken cancellationToken
    )
    {
        var current = await CurrentAsync(scope, type, id, mode, false, cancellationToken)
                .ConfigureAwait(false)
            ?? throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");

        // WHY: The key is the address of the record, so a write to another address fails before its conditions are
        // evaluated against a resource it does not address.
        await RequireKeysAsync(scope, current.Snapshot, cancellationToken)
            .ConfigureAwait(false);

        if (guard is not null)
        {
            guard(
                await ProjectCallerAsync(scope, type, current.Snapshot, false, cancellationToken)
                    .ConfigureAwait(false));
        }

        return current;
    }

    private async Task<(ScimResourceRecord Row, ScimResourceSnapshot Snapshot)?> CurrentAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimDeviceAccessMode? mode,
        bool grantedAttributesOnly,
        CancellationToken cancellationToken
    )
    {
        var row = await CurrentRowAsync(scope, type, id, mode, cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        var permitted = grantedAttributesOnly
            ? GrantedFields(scope, type)
            : null;

        var json = await ScimAttributeRepository
                .ReadAsync(_context, scope, id, type, permitted, cancellationToken)
                .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The SCIM attributes could not be loaded with their resource.");

        AddRowFields(json, row);
        if (IsUser(type))
        {
            var user = await _context
                .Set<ScimUser>()
                .AsNoTracking()
                .Where(value => value.StorageKey == row.StorageKey)
                .Select(value => new
                {
                    value.UserName,
                    value.Active,
                })
                .SingleAsync(cancellationToken)
                .ConfigureAwait(false);

            json[ScimAttributeNames.UserName] = user.UserName;
            if (user.Active.HasValue)
            {
                json[ScimAttributeNames.Active] = user.Active;
            }
        }

        if (grantedAttributesOnly)
        {
            if (ScimMembershipTarget.FieldForSchema(type.BaseSchema.Id) is not null)
            {
                var bodies = new Dictionary<string, JsonObject>(1, StringComparer.Ordinal) { [row.StorageKey] = json };
                await ScimMembershipSnapshotReader
                    .ReadAsync(
                        _context,
                        scope,
                        type,
                        scope.CanReadField,
                        [row.StorageKey],
                        bodies,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        else
        {
            await ScimMembershipRepository
                .ReadAsync(_context, scope, row, json, cancellationToken)
                .ConfigureAwait(false);
        }

        await _devices
            .ReadReturnedAsync(
                _context,
                scope,
                type,
                row,
                json,
                mode is ScimDeviceAccessMode.Patch or ScimDeviceAccessMode.Replace,
                cancellationToken)
            .ConfigureAwait(false);

        var snapshot = Snapshot(json, row);
        if (grantedAttributesOnly)
        {
            snapshot = await WithManagerDisplayAsync(scope, type, snapshot, cancellationToken)
                .ConfigureAwait(false);

            snapshot = ScimGrantedSnapshot.WithCheckedRelationships(snapshot, scope);
        }

        return (row, snapshot);
    }

    /// <summary>
    /// Lists the stored fields a caller may read, including the manager reference that resolves a readable manager
    /// display name.
    /// </summary>
    private static string[] GrantedFields(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    )
    {
        var resolveManager = ScimManagerDisplayReader.Target(scope, type, scope.CanReadField) is not null;

        return ScimAttributeRepository.PermittedFields(
            type,
            scope.CanReadSchema,
            (schema, path) => scope.CanReadField(schema, path)
                || (resolveManager
                    && schema == ScimIdentitySchemas.EnterpriseUser.Id
                    && path is ScimAttributePaths.ManagerValue or ScimAttributePaths.ManagerRef));
    }

    private static void AddRowFields(
        JsonObject json,
        ScimResourceRecord row
    )
    {
        if (row.ExternalId is not null)
        {
            json[ScimAttributeNames.ExternalId] = row.ExternalId;
        }

        if (row.DisplayName is not null)
        {
            json[ScimAttributeNames.DisplayName] = row.DisplayName;
        }
    }

    private async Task<ScimResourceRecord?> CurrentRowAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string id,
        ScimDeviceAccessMode? mode,
        CancellationToken cancellationToken
    )
    {
        await ScimEntraBindingState
            .RequireRequestedAsync(_context, scope, cancellationToken)
            .ConfigureAwait(false);

        var rows = Resources(scope, id);
        var denied = false;
        ScimResourceRecord? row;
        if (mode.HasValue
            && ScimDeviceGrants.Applies(type))
        {
            var allowed = ScimDeviceGrants.Allowed(_context, scope, mode.Value);
            if (scope.DiscloseObjectDenial)
            {
                var match = await rows
                    .Select(resource => new
                    {
                        Resource = resource,
                        Granted = allowed.Contains(resource.StorageKey),
                    })
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                row = match?.Resource;
                denied = match is { Granted: false };
            }
            else
            {
                row = await rows
                    .Where(resource => allowed.Contains(resource.StorageKey))
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        else
        {
            row = await rows
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        if (row is null
            || !MatchesIdentity(row, scope, id, type))
        {
            return null;
        }

        if (mode == ScimDeviceAccessMode.Read
            && !ScimGrantedSnapshot.CanIdentify(scope, type))
        {
            if (!scope.DiscloseObjectDenial)
            {
                return null;
            }

            denied = true;
        }

        if (denied)
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.Forbidden, null, "Resource access denied.");
        }

        return row;
    }

    private async Task<T> RequiredDetailAsync<T>(
        ScimResourceRecord row,
        CancellationToken cancellationToken
    )
        where T : class
    {
        var detail = await _context
            .Set<T>()
            .AsNoTracking()
            .SingleAsync(
                value => EF.Property<string>(value, nameof(ScimUser.StorageKey)) == row.StorageKey,
                cancellationToken)
            .ConfigureAwait(false);

        return TrackCurrent(detail);
    }

    private ScimResourceRecord TrackCurrent(
        ScimResourceRecord row
    )
    {
        var current = TrackCurrent(row, row.StorageKey);
        ScimIdOrderPrefix.InitializeTrackedValue(_context.Entry(current));

        return current;
    }

    private T TrackCurrent<T>(
        T row
    )
        where T : class => TrackCurrent(
        row,
        _context
            .Entry(row)
            .Property<string>(nameof(ScimUser.StorageKey))
            .CurrentValue);

    internal T TrackCurrent<T>(
        T row,
        string key
    )
        where T : class
    {
        var existing = _context
            .Set<T>()
            .Local
            .FindEntry(key);

        if (existing is null)
        {
            return _context.Attach(row)
                .Entity;
        }

        existing.CurrentValues.SetValues(row);
        existing.OriginalValues.SetValues(row);
        existing.State = EntityState.Unchanged;

        return existing.Entity;
    }
}
