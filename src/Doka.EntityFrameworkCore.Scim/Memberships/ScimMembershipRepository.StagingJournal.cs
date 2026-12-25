namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimMembershipRepository
{
    private sealed partial class Staging
    {
        /// <summary>
        ///     Advances the revision of a resource whose membership view changed, journals the change and returns the
        ///     resource with its changed paths.
        /// </summary>
        private (ScimResourceRecord Resource, string Paths) StageDependentJournal(
            string key,
            JsonObject? previousView,
            Dictionary<ScimResourceTypeDefinition, string> renamePaths
        )
        {
            var resource = _resources[key];
            var entry = _db.Entry(resource);
            var revision = resource.Revision;
            entry.Property(r => r.Revision)
                .CurrentValue = checked(revision + 1);

            entry.Property(r => r.ModifiedUtcTicks)
                .CurrentValue = _changedUtcTicks;

            ScimChannelState.AdvanceBase(_scope, entry);
            _session.Approve(entry);
            var capture = previousView is null
                ? (RenamePaths(resource, renamePaths), null)
                : DependentCapture(key, resource, previousView);

            _session.Approve(
                _db.Add(
                    new ScimJournalEntry
                    {
                        StorageKey = key,
                        InventoryDigest = resource.InventoryDigest,
                        SchemaId = resource.BaseSchemaId,
                        TenantId = _scope.TenantId,
                        SourceId = _scope.SourceId,
                        ResourceId = resource.Id,
                        ResourceType = resource.ResourceType,
                        ActorId = _scope.ActorId,
                        Operation = "membership",
                        OperationId = _operationId,
                        RunId = _scope.FileWrite?.RunId,
                        RunPosition = _scope.FileWrite?.Position,
                        PreviousRevision = revision,
                        Revision = checked(revision + 1),
                        ChangedUtcTicks = _changedUtcTicks,
                        ChangedAttributes = _journalProtection.SealText(
                            resource.BaseSchemaId,
                            _scope,
                            resource.Id,
                            checked(revision + 1),
                            ScimJournalProtection.Paths,
                            capture.Paths),
                        ReleasedValues = _journalProtection.Seal(
                            resource.BaseSchemaId,
                            _scope,
                            resource.Id,
                            checked(revision + 1),
                            ScimJournalProtection.Values,
                            capture.Values),
                    }));

            return (resource, capture.Paths);
        }

        /// <summary>Advances the channel versions of the resources whose membership view changed.</summary>
        private Task StageDependentVersionsAsync(
            List<(ScimResourceRecord Resource, string Paths)> changes,
            CancellationToken cancellationToken
        ) => ScimChannelState.StageVersionsAsync(
            _db,
            _session,
            _scope,
            changes
                .Select(change =>
                {
                    var type = ScimMembershipReference.Definition(_scope, change.Resource);

                    return new ScimChannelChange(
                        type,
                        change.Resource,
                        change
                            .Paths
                            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                            .Select(path => ScimChannelField.FromJournalPath(type, path))
                            .ToHashSet());
                })
                .ToList(),
            cancellationToken);

        private string RenamePaths(
            ScimResourceRecord resource,
            Dictionary<ScimResourceTypeDefinition, string> renamePaths
        )
        {
            var type = ScimMembershipReference.Definition(_scope, resource);
            if (renamePaths.TryGetValue(type, out var paths))
            {
                return paths;
            }

            // WHY: Every other array element and every other membership field survives a pure rename unchanged.
            paths = ScimJournalCapture.Read(
                    _scope,
                    type,
                    _journalPolicy,
                    DisplayView(
                        _before
                            .GetProperty(ScimAttributeNames.DisplayName)
                            .GetString()),
                    DisplayView(_owner.DisplayName),
                    [])
                .Paths;

            renamePaths.Add(type, paths);

            return paths;
        }

        private (string Paths, string? Values) DependentCapture(
            string key,
            ScimResourceRecord resource,
            JsonObject previousView
        )
        {
            var range = _journalDeltaRanges.GetValueOrDefault(key);

            return CaptureDependent(
                _scope,
                resource,
                _owner,
                _journalPolicy,
                CollectionsMarshal
                    .AsSpan(_deltas)
                    .Slice(range.Start, range.Count),
                _resources,
                _renamed,
                previousView);
        }

        private ScimMembershipPair Pair(
            string group,
            string member
        ) => new(_resources[group].Id, _resources[member].Id, _resources[member].ResourceType);

        private ScimMembershipChangeSet ChangeSet(
            Dictionary<string, ScimGroupMemberRecord>.KeyCollection addedMembers
        )
        {
            // WHY: The fluent projection stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            IReadOnlyList<ScimMembershipEdgeChange> directDeltas = _includeDirectChanges
                ? Array.AsReadOnly(
                    _removed
                        .Select(edge => new ScimMembershipEdgeChange(Pair(edge.Group, edge.Member), false))
                        .Concat(
                            addedMembers.Select(member
                                => new ScimMembershipEdgeChange(Pair(_owner.StorageKey, member), true)))
                        .ToArray())
                : [];

            IReadOnlyList<ScimMembershipReachabilityChange> reachability = _includeDerivedChanges
                ? Array.AsReadOnly(
                    _deltas
                        .Select(delta => new ScimMembershipReachabilityChange(
                            Pair(delta.Group, delta.Member),
                            delta.WasDirect,
                            delta.IsDirect))

                        // WHY: The fluent chain stays an explicit materialization instead of a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray())
                : [];

            return new ScimMembershipChangeSet(_operationId, directDeltas, reachability);
        }
    }
}
