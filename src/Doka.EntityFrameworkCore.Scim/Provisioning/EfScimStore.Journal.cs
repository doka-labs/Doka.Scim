namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    // WHY: The synchronous parts (entry, publication change, mapping links) are separate methods. What remains are
    // ordered awaits inside the resource transaction; moving one into a helper adds a state machine per write.
    private async Task RecordChangeAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord row,
        ScimResourceSnapshot? before,
        ScimResourceSnapshot? after,
        string verb,
        ScimCreateSession session,
        IReadOnlyList<string> protectedChanges,
        ImmutableArray<ScimPatchOperation> patch,
        string? writeConfirmation,
        Dictionary<string, ScimResourceRecord>? membershipTargets,
        IReadOnlyCollection<string>? readers,
        CancellationToken cancellationToken
    )
    {
        before = ForOrdinaryConsumers(type, before);
        after = ForOrdinaryConsumers(type, after);
        var previous = before?.Resource ?? default;
        var next = after?.Resource ?? default;
        await ScimJournalInventory
            .RequireAsync(_context, scope, session, cancellationToken)
            .ConfigureAwait(false);

        var capture = ScimJournalCapture.Read(scope, type, _journalPolicy, previous, next, protectedChanges);
        var entry = JournalEntry(
            scope,
            type,
            row,
            before,
            after,
            verb,
            session,
            capture,
            writeConfirmation);

        var memberships = await ScimMembershipRepository
            .StageAsync(
                _context,
                scope,
                row,
                type,
                previous,
                next,
                session,
                entry.OperationId,
                entry.ChangedUtcTicks,
                verb == "patch",
                _journalPolicy,
                JournalProtection,
                membershipTargets,
                includeDirectChanges: _membershipMappings.Length > 0 || _publishers.Length > 0,
                includeDerivedChanges: _membershipMappings.Length > 0,
                cancellationToken)
            .ConfigureAwait(false);

        if (after is null)
        {
            session.Approve(_context.Remove(row));
        }

        session.Approve(_context.Add(entry));
        scope.FileWrite?.OperationId = entry.OperationId;
        if (memberships.Direct.Count != 0
            || memberships.Derived.Count != 0)
        {
            foreach (var mapping in _membershipMappings)
            {
                session.BeginHostMapping();
                await mapping
                    .StageAsync(_context, scope, memberships, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (_resourceMappings.Length > 0)
        {
            var staged = ResourceChange(type, entry, capture.Paths, before, after);
            var deleted = after is null
                ? ScimOwnedDeletionRestriction.Deleted(_context)
                : null;

            foreach (var mapping in _resourceMappings)
            {
                session.BeginHostMapping();
                await mapping
                    .StageAsync(_context, scope, staged, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (deleted is not null)
            {
                // WHY: A local row can still depend on the application object of the deleted resource. The key
                // that protects it refuses the unit, and the store needs these keys to prove that cause.
                session.OwnedDeletionRestrictions.AddRange(ScimOwnedDeletionRestriction.Capture(_context, deleted));
            }
        }

        if (_publishers.Length > 0)
        {
            var change = PublicationChange(
                    scope,
                    type,
                    row,
                    verb,
                    session,
                    entry,
                    capture.Paths) with
                {
                    Readers = readers,
                };

            foreach (var publisher in _publishers)
            {
                var publications = await publisher
                    .PrepareAsync(
                        change,
                        new ScimPublicationState(
                            before,
                            after,
                            patch,
                            protectedChanges,
                            ScimTextOrderOptions.Of(_context)),
                        cancellationToken)
                    .ConfigureAwait(false);

                foreach (var publication in publications)
                {
                    await EfScimSetStore<TContext>
                        .StagePublicationAsync(
                            _context,
                            session,
                            change,
                            publication,
                            memberships.Direct,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        LinkMappings(session, entry, row);
    }

    private static ScimResourceChange ResourceChange(
        ScimResourceTypeDefinition type,
        ScimJournalEntry entry,
        string paths,
        ScimResourceSnapshot? before,
        ScimResourceSnapshot? after
    ) => new(
        type,
        entry.ResourceId,
        entry.Operation,
        entry.OperationId,
        entry.PreviousRevision,
        entry.Revision,
        new DateTimeOffset(entry.ChangedUtcTicks, TimeSpan.Zero),
        paths.Split(' ', StringSplitOptions.RemoveEmptyEntries),
        before,
        after);

    /// <summary>Links the delivery and account events staged by this write to its journal entry.</summary>
    private void LinkMappings(
        ScimCreateSession session,
        ScimJournalEntry entry,
        ScimResourceRecord row
    )
    {
        var links = _context
            .ChangeTracker
            .Entries<ScimDeliveryMessage>()
            .Where(item => item.State == EntityState.Added
                && item.Entity.OperationId == entry.OperationId
                && item.Entity.ResourceId == row.Id
                && item.Entity.ResourceRevision == entry.Revision)
            .Select(item => new ScimJournalMappingLink(
                "delivery",
                item.Entity.Id,
                item.Entity.Target,
                item.Entity.Mapping,
                item.Entity.Generation))
            .Concat(
                _context
                    .ChangeTracker
                    .Entries<ScimAccountEvent>()
                    .Where(item => item.State == EntityState.Added && item.Entity.OperationId == entry.OperationId)
                    .Select(item => new ScimJournalMappingLink(
                        "account",
                        item.Entity.Id,
                        item.Entity.AccountId,
                        null,
                        item.Entity.Generation)
                    {
                        StatusOrigin = item.Entity.DesiredOrigin,
                    }))
            .ToArray();

        session.LinkMappings(_context.Entry(entry), links);
    }

    private static ScimResourceSnapshot? ForOrdinaryConsumers(
        ScimResourceTypeDefinition type,
        ScimResourceSnapshot? snapshot
    ) => snapshot is null
        ? null
        : ScimDeviceCredentialStore.ForOrdinaryConsumers(type, snapshot);

    private ScimJournalEntry JournalEntry(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord row,
        ScimResourceSnapshot? before,
        ScimResourceSnapshot? after,
        string verb,
        ScimCreateSession session,
        (string Paths, string? Values) capture,
        string? writeConfirmation
    )
    {
        var revision = after?.Revision ?? checked(row.Revision + 1);

        return new ScimJournalEntry
        {
            InventoryDigest = row.InventoryDigest,
            SchemaId = row.BaseSchemaId,
            ReleasedValues =
                JournalProtection.Seal(
                    row.BaseSchemaId,
                    scope,
                    row.Id,
                    revision,
                    ScimJournalProtection.Values,
                    capture.Values),
            WriteConfirmation = writeConfirmation,
            StorageKey = row.StorageKey,
            TenantId = scope.TenantId,
            SourceId = scope.SourceId,
            ResourceId = row.Id,
            ResourceType = type.Name,
            ActorId = scope.ActorId,
            Operation = verb,
            OperationId = session.OperationId,
            RunId = scope.FileWrite?.RunId,
            RunPosition = scope.FileWrite?.Position,
            PreviousRevision = before?.Revision,
            Revision = revision,
            ChangedUtcTicks = after is null
                ? _clock.GetUtcNow()
                    .UtcTicks
                : row.ModifiedUtcTicks,
            ChangedAttributes = JournalProtection.SealText(
                row.BaseSchemaId,
                scope,
                row.Id,
                revision,
                ScimJournalProtection.Paths,
                capture.Paths),
        };
    }

    private static ScimPublicationChange PublicationChange(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord row,
        string verb,
        ScimCreateSession session,
        ScimJournalEntry entry,
        string paths
    )
    {
        var method = verb switch
        {
            "create" => ScimHttpMethods.Post,
            "replace" => ScimHttpMethods.Put,
            "patch" => ScimHttpMethods.Patch,
            "delete" => ScimHttpMethods.Delete,
            _ => throw new InvalidOperationException("Unknown SCIM write."),
        };

        return new ScimPublicationChange(
            scope,
            type,
            row.Id,
            method,
            session.AsyncExecution?.Intent.TransactionId ?? session.OperationId,
            entry.Revision,
            new DateTimeOffset(entry.ChangedUtcTicks, TimeSpan.Zero),
            paths.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
