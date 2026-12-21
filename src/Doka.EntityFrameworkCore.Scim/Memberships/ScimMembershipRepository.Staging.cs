namespace Doka.EntityFrameworkCore.Scim;

internal static partial class ScimMembershipRepository
{
    /// <summary>
    /// Owns the state of one membership write: the reconciled direct edges, the derived affiliation deltas Graph
    /// reports for them and the journal entries of the resources whose membership view changed.
    /// </summary>
    private sealed partial class Staging
    {
        private readonly IQueryable<ScimGroupAffiliationRecord> _affiliations;
        private readonly JsonElement _after;
        private readonly JsonElement _before;
        private readonly HashSet<string> _changedParents = new(StringComparer.Ordinal);
        private readonly long _changedUtcTicks;
        private readonly HashSet<string> _changedViews = new(StringComparer.Ordinal);
        private readonly DbContext _db;
        private readonly bool _deleting;
        private readonly List<(string Group, string Member, bool? WasDirect, bool? IsDirect)> _deltas = [];
        private readonly IQueryable<ScimGroupMemberRecord> _direct;
        private readonly bool _includeDerivedChanges;
        private readonly bool _includeDirectChanges;
        private readonly string _inventory;
        private readonly Dictionary<string, (int Start, int Count)> _journalDeltaRanges = new(StringComparer.Ordinal);
        private readonly ScimJournalPolicy _journalPolicy;
        private readonly ScimJournalProtection _journalProtection;
        private readonly Dictionary<string, ScimResourceRecord>? _membershipTargets;
        private readonly string _operationId;
        private readonly ScimResourceRecord _owner;
        private readonly ScimResourceTypeDefinition _ownerType;
        private readonly bool _patch;
        private readonly HashSet<(string Group, string Member)> _removed = [];
        private readonly ScimProvisioningScope _scope;
        private readonly ScimCreateSession _session;
        private Dictionary<string, ScimGroupMemberRecord> _desired = [];
        private bool _renamed;
        private Dictionary<string, ScimResourceRecord> _resources = [];
        private LocalView<ScimGroupMemberRecord>? _trackedEdges;

        public Staging(
            DbContext db,
            ScimProvisioningScope scope,
            ScimResourceRecord owner,
            ScimResourceTypeDefinition ownerType,
            JsonElement before,
            JsonElement after,
            ScimCreateSession session,
            string operationId,
            long changedUtcTicks,
            bool patch,
            ScimJournalPolicy journalPolicy,
            ScimJournalProtection journalProtection,
            Dictionary<string, ScimResourceRecord>? membershipTargets,
            bool includeDirectChanges,
            bool includeDerivedChanges
        )
        {
            _db = db;
            _scope = scope;
            _owner = owner;
            _ownerType = ownerType;
            _before = before;
            _after = after;
            _session = session;
            _operationId = operationId;
            _changedUtcTicks = changedUtcTicks;
            _patch = patch;
            _journalPolicy = journalPolicy;
            _journalProtection = journalProtection;
            _membershipTargets = membershipTargets;
            _includeDirectChanges = includeDirectChanges;
            _includeDerivedChanges = includeDerivedChanges;
            _deleting = after.ValueKind == JsonValueKind.Undefined;
            _inventory = owner.InventoryDigest;
            var inventory = _inventory;
            _direct = db
                .Set<ScimGroupMemberRecord>()
                .AsNoTracking()
                .Where(r => r.InventoryDigest == inventory);

            _affiliations = db
                .Set<ScimGroupAffiliationRecord>()
                .AsNoTracking()
                .Where(r => r.InventoryDigest == inventory);
        }

        public async Task<ScimMembershipChangeSet> StageAsync(
            CancellationToken cancellationToken
        )
        {
            var addedMembers = await ReconcileDirectEdgesAsync(cancellationToken)
                .ConfigureAwait(false);

            if (addedMembers is null)
            {
                return Unchanged();
            }

            await AdvanceGenerationAsync(_db, _inventory, _session, cancellationToken)
                .ConfigureAwait(false);

            // WHY: The parents lose the deleted owner from their member lists once the edges are saved, so their
            // previous views are read first.
            var parentViews = await ReadParentViewsAsync(cancellationToken)
                .ConfigureAwait(false);

            if (addedMembers.Count != 0
                || _removed.Count != 0)
            {
                var topology = await ScimMembershipGraph
                    .SaveAsync(_db, _inventory, token => _session.SaveWithinUnitAsync(_db, token), cancellationToken)
                    .ConfigureAwait(false);

                await StageAffiliationsAsync(topology, cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: A rename changes existing members' display even when no path to them gains or loses an edge.
            if (_renamed)
            {
                await foreach (var member in RenamedMembers()
                    .AsAsyncEnumerable()
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    AddRenamedMember(member);
                }
            }

            await JournalDependentsAsync(parentViews, cancellationToken)
                .ConfigureAwait(false);

            return ChangeSet(addedMembers);
        }

        /// <summary>
        ///     Reconciles the stored direct edges of the owner with the desired members; returns the added members, or
        ///     null when the write leaves the memberships unchanged.
        /// </summary>
        private async Task<Dictionary<string, ScimGroupMemberRecord>.KeyCollection?> ReconcileDirectEdgesAsync(
            CancellationToken cancellationToken
        )
        {
            var field = ScimMembershipTarget.FieldForSchema(_owner.BaseSchemaId);
            if (field is null
                || (!_deleting && field != ScimAttributeNames.Members))
            {
                return null;
            }

            _desired = ScimMembershipReference.Parse(_scope, _owner, _after);
            var newGroup = _before.ValueKind == JsonValueKind.Undefined && !_deleting;
            if (newGroup && _desired.Count == 0)
            {
                return null;
            }

            _renamed = !_deleting
                && _before.ValueKind == JsonValueKind.Object
                && _before.TryGetProperty(ScimAttributeNames.DisplayName, out var previousName)
                && previousName.GetString() != _owner.DisplayName;

            _resources = _membershipTargets ?? new Dictionary<string, ScimResourceRecord>(StringComparer.Ordinal);
            _resources[_owner.StorageKey] = _owner;
            await ValidateTargetsAsync(
                    _db,
                    _scope,
                    _owner,
                    _ownerType,
                    _desired,
                    _resources,
                    cancellationToken)
                .ConfigureAwait(false);

            var unchangedMembers = HasUnchangedMembers(newGroup);
            if (unchangedMembers)
            {
                if (!_renamed)
                {
                    return null;
                }

                _desired.Clear();
            }

            var existing = newGroup || unchangedMembers
                ? AsyncEnumerable.Empty<ScimGroupMemberRecord>()
                : ExistingEdges(_direct, _owner.StorageKey, _deleting)
                    .TagWith("SCIM direct membership reconciliation")
                    .AsAsyncEnumerable();

            await foreach (var old in existing
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                ReconcileEdge(old);
            }

            var addedMembers = StageAddedEdges();

            return _removed.Count == 0 && addedMembers.Count == 0 && !_renamed && !_deleting
                ? null
                : addedMembers;
        }

        /// <summary>
        ///     Reads the member lists of the groups that lose the deleted owner, before the edges are saved.
        /// </summary>
        private async Task<Dictionary<string, JsonObject>> ReadParentViewsAsync(
            CancellationToken cancellationToken
        )
        {
            _changedParents.Remove(_owner.StorageKey);
            var views = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            foreach (var keys in _changedParents.Chunk(128))
            {
                await foreach (var edge in MemberValues(_direct.Where(row => keys.Contains(row.GroupKey)))
                    .AsAsyncEnumerable()
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    AddPreviousValue(views, edge.GroupKey, ScimAttributeNames.Members, MemberItem(edge));
                }
            }

            await LoadResourcesAsync(_db, _owner, _changedParents, _resources, cancellationToken)
                .ConfigureAwait(false);

            return views;
        }

        /// <summary>
        ///     Stages the affiliation changes Graph reports for the saved edges, ordered by member, and remembers the
        ///     journal delta range of every member whose group view changed.
        /// </summary>
        private async Task StageAffiliationsAsync(
            ScimMembershipTopologyChange topology,
            CancellationToken cancellationToken
        )
        {
            var gained = topology.Gained.ToHashSet();
            var lost = topology.Lost.ToHashSet();

            // WHY: An added or removed edge whose pair stays reachable through another path only changes the
            // direct flag of the stored affiliation.
            var flipped = topology
                .AddedEdges
                .Where(pair => !gained.Contains(pair))
                .Concat(topology.RemovedEdges.Where(pair => !lost.Contains(pair)))
                .ToArray();

            var prior = await PriorAffiliationsAsync(lost.Concat(flipped), cancellationToken)
                .ConfigureAwait(false);

            var deltas = gained
                .Select(pair => (pair.Group, pair.Member, (bool?)null, (bool?)topology.AddedEdges.Contains(pair)))
                .Concat(
                    lost.Select(pair => (pair.Group, pair.Member, (bool?)Prior(pair)
                        .Direct, (bool?)null)))
                .Concat(
                    flipped.Select(pair => (pair.Group, pair.Member, (bool?)Prior(pair)
                        .Direct, (bool?)topology.AddedEdges.Contains(pair))))
                .OrderBy(delta => delta.Member, StringComparer.Ordinal)
                .ThenBy(delta => delta.Group, StringComparer.Ordinal)
                .ToArray();

            await LoadResourcesAsync(
                    _db,
                    _owner,
                    deltas.SelectMany(delta => new[] { delta.Group, delta.Member }),
                    _resources,
                    cancellationToken)
                .ConfigureAwait(false);

            foreach (var delta in deltas)
            {
                StageAffiliation(delta, prior);
            }

            RememberChangedViews();

            ScimGroupAffiliationRecord Prior(
                (string Group, string Member) pair
            ) => prior.GetValueOrDefault(pair)
                ?? throw new InvalidOperationException("The stored group affiliations miss a reachable membership.");
        }

        /// <summary>Loads the stored affiliations of the given pairs and tracks only those for change.</summary>
        private async Task<Dictionary<(string Group, string Member), ScimGroupAffiliationRecord>>
            PriorAffiliationsAsync(
                IEnumerable<(string Group, string Member)> pairs,
                CancellationToken cancellationToken
            )
        {
            var wanted = pairs.ToHashSet();
            var rows = new Dictionary<(string Group, string Member), ScimGroupAffiliationRecord>();
            var local = _db.Set<ScimGroupAffiliationRecord>()
                .Local;

            foreach (var members in wanted
                .Select(pair => pair.Member)
                .Distinct(StringComparer.Ordinal)
                .Chunk(128))
            {
                await foreach (var row in _affiliations
                    .TagWith("SCIM prior membership projection")
                    .Where(r => members.Contains(r.MemberKey))
                    .AsAsyncEnumerable()
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (wanted.Contains((row.GroupKey, row.MemberKey)))
                    {
                        rows.Add((row.GroupKey, row.MemberKey), Track(row, local));
                    }
                }
            }

            return rows;
        }

        /// <summary>
        ///     Validates the changed group references and journals every resource whose membership view changed.
        /// </summary>
        private async Task JournalDependentsAsync(
            Dictionary<string, JsonObject> parentViews,
            CancellationToken cancellationToken
        )
        {
            var groupKeys = _deltas
                .Select(delta => delta.Group)
                .Concat(_removed.Select(edge => edge.Group));

            await LoadResourcesAsync(_db, _owner, groupKeys, _resources, cancellationToken)
                .ConfigureAwait(false);

            ValidateGroupReferences();
            _changedViews.Remove(_owner.StorageKey);
            Dictionary<ScimResourceTypeDefinition, string> renamePaths = [];
            List<(ScimResourceRecord Resource, string Paths)> changes = [];
            foreach (var key in _changedParents)
            {
                changes.Add(StageDependentJournal(key, parentViews[key], renamePaths));
            }

            var topologyChangedMembers = _renamed && _journalPolicy.GetType() == typeof(ScimJournalPolicy)
                ? _journalDeltaRanges.Keys
                : null;

            await foreach (var (key, previousView) in ReadDependentViewsAsync(
                    _db,
                    _scope,
                    _inventory,
                    _renamed
                        ? (_owner.StorageKey, _before
                            .GetProperty(ScimAttributeNames.DisplayName)
                            .GetString())
                        : null,
                    _changedViews,
                    topologyChangedMembers,
                    cancellationToken)
                .ConfigureAwait(false))
            {
                changes.Add(StageDependentJournal(key, previousView, renamePaths));
            }

            await StageDependentVersionsAsync(changes, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
