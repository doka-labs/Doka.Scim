namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimMembershipRepository
{
    private sealed partial class Staging
    {
        private ScimMembershipChangeSet Unchanged() => new(_operationId, [], []);

        private bool HasUnchangedMembers(
            bool newGroup
        ) => !newGroup
            && !_deleting
            && _before.TryGetProperty(ScimAttributeNames.Members, out var previousMembers)
            && _after.TryGetProperty(ScimAttributeNames.Members, out var nextMembers)
            && JsonElement.DeepEquals(previousMembers, nextMembers);

        private EntityEntry<ScimGroupMemberRecord> TrackEdge(
            ScimGroupMemberRecord edge
        )
        {
            _trackedEdges ??= _db.Set<ScimGroupMemberRecord>()
                .Local;

            return _trackedEdges.FindEntryUntyped([_inventory, edge.GroupKey, edge.MemberKey]) ?? _db.Attach(edge);
        }

        /// <summary>Keeps, updates or deletes one stored direct edge against the desired members.</summary>
        private void ReconcileEdge(
            ScimGroupMemberRecord old
        )
        {
            if (old.GroupKey == _owner.StorageKey
                && _desired.Remove(old.MemberKey, out var updated))
            {
                UpdateEdge(old, updated);
                return;
            }

            _removed.Add((old.GroupKey, old.MemberKey));
            _changedParents.Add(old.GroupKey);
            var deleted = TrackEdge(old);
            deleted.State = EntityState.Deleted;
            _session.Approve(deleted);
        }

        private void UpdateEdge(
            ScimGroupMemberRecord old,
            ScimGroupMemberRecord updated
        )
        {
            if (!_patch
                && (Conflicts(old.Display, updated.Display)
                    || (old.Reference is not null
                        && updated.Reference is not null
                        && old.Reference != updated.Reference
                        && !ScimMembershipReference.Equivalent(_scope, old.Reference, updated.Reference))
                    || Conflicts(old.Type, updated.Type)
                    || Conflicts(old.Value, updated.Value)))
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.Mutability,
                    "An assigned membership component is immutable.");
            }

            if (!_patch)
            {
                updated.Display = old.Display ?? updated.Display;
                updated.Type = old.Type ?? updated.Type;
                updated.Value = old.Value ?? updated.Value;
                updated.Reference = old.Reference ?? updated.Reference;
            }

            if (old.Value == updated.Value
                && old.Type == updated.Type
                && old.Display == updated.Display
                && old.Reference == updated.Reference)
            {
                if (old.Position != updated.Position)
                {
                    var reordered = TrackEdge(old);
                    reordered.Property(row => row.Position)
                        .CurrentValue = updated.Position;

                    _session.Approve(reordered);
                }

                return;
            }

            updated.PrepareSearch(ScimTextOrderOptions.Of(_db));
            var entry = TrackEdge(old);
            entry.CurrentValues.SetValues(updated);
            _session.Approve(entry);
        }

        private Dictionary<string, ScimGroupMemberRecord>.KeyCollection StageAddedEdges()
        {
            var order = ScimTextOrderOptions.Of(_db);
            foreach (var edge in _desired.Values)
            {
                edge.PrepareSearch(order);
                _session.Approve(_db.Add(edge));
            }

            return _desired.Keys;
        }

        private IQueryable<ScimResourceRecord> RenamedMembers()
        {
            var ownerKey = _owner.StorageKey;
            var inventory = _inventory;

            return from row in _affiliations
                join member in _db
                    .Set<ScimResourceRecord>()
                    .AsTracking() on row.MemberKey equals member.StorageKey
                where row.GroupKey == ownerKey
                    && member.InventoryDigest == inventory
                    && member.BaseSchemaId != ScimIdentitySchemas.Group.Id
                select member;
        }

        private void AddRenamedMember(
            ScimResourceRecord member
        )
        {
            _resources.TryAdd(member.StorageKey, member);
            if (ScimMembershipTarget.FieldForSchema(member.BaseSchemaId) == ScimAttributeNames.Groups)
            {
                _changedViews.Add(member.StorageKey);
            }
        }

        // WHY: Each read of DbSet.Local runs DetectChanges over every tracked entity, so the caller reads it once per
        // load. The lookup is by key, and the keys of tracked entities never change, so entities attached or added
        // after that read are found without another DetectChanges.
        private ScimGroupAffiliationRecord Track(
            ScimGroupAffiliationRecord committed,
            LocalView<ScimGroupAffiliationRecord> local
        )
        {
            var tracked = local.FindEntryUntyped([_inventory, committed.MemberKey, committed.GroupKey]);

            return tracked?.Entity
                ?? _db.Attach(committed)
                    .Entity;
        }

        /// <summary>Stages one affiliation change and records it as a delta.</summary>
        private void StageAffiliation(
            (string Group, string Member, bool? WasDirect, bool? IsDirect) delta,
            Dictionary<(string Group, string Member), ScimGroupAffiliationRecord> prior
        )
        {
            _deltas.Add(delta);
            if (delta is { WasDirect: null, IsDirect: { } added })
            {
                _session.Approve(
                    _db.Add(
                        new ScimGroupAffiliationRecord(
                            inventoryDigest: _inventory,
                            memberKey: delta.Member,
                            groupKey: delta.Group)
                        {
                            Direct = added,
                        }));

                return;
            }

            var entry = _db.Entry(prior[(delta.Group, delta.Member)]);
            if (delta.IsDirect is { } direct)
            {
                entry.Property(row => row.Direct)
                    .CurrentValue = direct;
            }
            else
            {
                entry.State = EntityState.Deleted;
            }

            _session.Approve(entry);
        }

        /// <summary>
        ///     Marks the members whose group view changed and remembers the range of their deltas, which are ordered by
        ///     member.
        /// </summary>
        private void RememberChangedViews()
        {
            var start = 0;
            while (start < _deltas.Count)
            {
                var member = _deltas[start].Member;
                var end = start + 1;
                while (end < _deltas.Count
                    && _deltas[end].Member == member)
                {
                    end++;
                }

                if (ScimMembershipTarget.FieldForSchema(_resources[member].BaseSchemaId) == ScimAttributeNames.Groups)
                {
                    _changedViews.Add(member);
                    if (member != _owner.StorageKey)
                    {
                        _journalDeltaRanges.Add(member, (start, end - start));
                    }
                }

                start = end;
            }
        }

        private void ValidateGroupReferences()
        {
            // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
            // arrays or spans.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _deltas.Count; index++)
            {
                var delta = _deltas[index];
                var subject = _resources[delta.Member];
                if (!delta.IsDirect.HasValue
                    || ScimMembershipTarget.FieldForSchema(subject.BaseSchemaId) != ScimAttributeNames.Groups)
                {
                    continue;
                }

                var definition = ScimMembershipReference.Definition(_scope, subject);
                var group = ScimMembershipReference.Definition(_scope, _resources[delta.Group]);
                if (!definition.TryResolveAttribute(
                        null,
                        ScimAttributeNames.Groups,
                        ScimAttributeNames.Ref,
                        out var allowed)
                    || !allowed.ReferenceTypes.Contains(group.Name))
                {
                    throw ScimMembershipReference.Invalid();
                }
            }
        }
    }
}
