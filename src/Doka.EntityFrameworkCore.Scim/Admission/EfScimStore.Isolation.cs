namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext> : IScimBulkResourceIsolation, IScimHostUnitOfWork
{
    bool IScimBulkResourceIsolation.CanExecutePair(
        ScimBulkCommand command,
        IScimBulkResourceIsolation other,
        ScimBulkCommand otherCommand
    )
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(otherCommand);

        // WHY: The unscoped contract cannot rule out a manager relationship.
        return false;
    }

    async Task<bool> IScimBulkResourceIsolation.CanExecuteScopedPairAsync(
        string tenantId,
        string sourceId,
        ScimBulkCommand first,
        IScimBulkResourceIsolation firstWriter,
        ScimBulkCommand second,
        IScimBulkResourceIsolation secondWriter,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (firstWriter is not EfScimStore<TContext> a
            || secondWriter is not EfScimStore<TContext> b
            || Transaction.Current is not null
            || !IsDisplayPatch(first)
            || !IsDisplayPatch(second)
            || first.ResourceId is not { } firstResource
            || second.ResourceId is not { } secondResource
            || firstResource == secondResource
            || !QueuesInventoryWriters()
            || !HasIsolatedWriter()
            || !a.HasIsolatedWriter()
            || !b.HasIsolatedWriter()
            || !HasSeparateConnection(a)
            || !HasSeparateConnection(b)
            || !a.HasSeparateConnection(b))
        {
            return false;
        }

        var firstKey = ScimIdentityReservation.KeyFor(tenantId, sourceId, firstResource);
        var secondKey = ScimIdentityReservation.KeyFor(tenantId, sourceId, secondResource);
        var valueField = ScimIdentityReservation.KeyFor(
            first.ResourceType.Name,
            ScimIdentitySchemas.EnterpriseUser.Id,
            ScimAttributePaths.ManagerValue);

        var referenceField = ScimIdentityReservation.KeyFor(
            first.ResourceType.Name,
            ScimIdentitySchemas.EnterpriseUser.Id,
            ScimAttributePaths.ManagerRef);

        var firstId = ScimIdentitySearchKeys.Match(first.ResourceId);
        var secondId = ScimIdentitySearchKeys.Match(second.ResourceId);

        return !await _context
            .Set<ScimAttributeRecord>()
            .AnyAsync(
                row => row.HasAssignedValue
                    && (row.StorageKey == firstKey || row.StorageKey == secondKey)
                    && ((row.FieldKey == valueField
                            && (row.ScalarMatchKey == null
                                || row.ScalarMatchKey
                                == (row.StorageKey == firstKey
                                    ? secondId
                                    : firstId)))
                        || (row.FieldKey == referenceField
                            && (row.ManagerTargetKey == "-"
                                || row.ManagerTargetKey
                                == (row.StorageKey == firstKey
                                    ? secondKey
                                    : firstKey)))),
                cancellationToken)
            .ConfigureAwait(false);
    }

    bool IScimHostUnitOfWork.HasTransaction => _context.Database.CurrentTransaction is not null
        || Transaction.Current is not null
        || _context.Database.GetEnlistedTransaction() is not null;

    bool IScimHostUnitOfWork.HasPendingChanges => _context.ChangeTracker.HasChanges();

    // WHY: A pair runs only where two overlapping writes to one inventory never end each other. SQLite admits one
    // writer, so the second waits for the first. MariaDB and MySQL decide under repeatable read: the two renames write
    // disjoint rows, and an existing compatibility fence row lets the second wait for the first. PostgreSQL ends one
    // of them at its commit, which leaves that operation unconfirmed, and no other engine is qualified.
    private bool QueuesInventoryWriters()
        => _context.Database.ProviderName is "Microsoft.EntityFrameworkCore.Sqlite" or "Doka.EntityFrameworkCore.MySql";

    private bool HasSeparateConnection(
        EfScimStore<TContext> peer
    )
    {
        if (ReferenceEquals(_context, peer._context))
        {
            return false;
        }

        var firstConnection = _context.Database.GetDbConnection();
        var secondConnection = peer._context.Database.GetDbConnection();

        return !ReferenceEquals(firstConnection, secondConnection)
            && Equals(_context.Database.ProviderName, peer._context.Database.ProviderName)
            && ReferenceEquals(_context.Model, peer._context.Model)
            && firstConnection.ConnectionString == secondConnection.ConnectionString;
    }

    private bool HasIsolatedWriter() => _context.Database.CurrentTransaction is null
        && !_context
            .ChangeTracker
            .Entries()
            .Any()
        && _resourceMappings.Length == 0
        && _membershipMappings.Length == 0
        && _mappings.Length == 0
        && _names is ScimUserNamePreparation;

    private static bool IsDisplayPatch(
        ScimBulkCommand command
    )
    {
        if (command.Method != ScimHttpMethods.Patch
            || !ReferenceEquals(command.ResourceType, ScimIdentityResourceTypes.User)
            || command.ResourceId is null
            || command.Data is not { ValueKind: JsonValueKind.Object } data)
        {
            return false;
        }

        var operations = ScimPatchParser.ParseElement(data, command.ResourceType);

        return operations is [{ Action: ScimPatchAction.Replace or ScimPatchAction.Add, Assignments: [var assignment] }]
            && assignment.Path.SchemaId == ScimIdentitySchemas.User.Id
            && assignment.Path.Parent.Name == ScimAttributeNames.DisplayName
            && assignment.Path.Child is null
            && assignment.Path.Selector is null
            && assignment.Value.ValueKind == JsonValueKind.String;
    }
}
