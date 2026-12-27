namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimFileChannel
{
    private sealed partial class Run
    {
        /// <summary>
        ///     Reads the key of every record and resolves it through the SCIM search, and lists the removals of a
        ///     complete run. A record without a readable key, or a key that could not be resolved, withholds the
        ///     removals of its kind.
        /// </summary>
        internal async Task<Plan> PlanAsync(
            ScimFileResource format,
            ScimSourceSyncKind kind,
            IReadOnlyList<ScimSourceRow> rows,
            IReadOnlyList<ScimUnreadRecord> unread,
            CancellationToken cancellationToken
        )
        {
            var plan = new Plan(format, kind) { Withheld = unread.Count != 0 };
            foreach (var record in unread)
            {
                Add(kind, record.Position, null, ScimSourceSyncOutcome.Unreadable, record.Code);
            }

            var keyed = new List<(ScimSourceRow Row, string Key)>();
            foreach (var row in rows)
            {
                var (key, failure) = ReadKey(row, format);
                if (key is not null)
                {
                    keyed.Add((row, key));
                    continue;
                }

                plan.Withheld = true;
                Add(
                    kind,
                    row.Position,
                    null,
                    failure is null
                        ? ScimSourceSyncOutcome.MissingKey
                        : ScimSourceSyncOutcome.InvalidRow,
                    failure);
            }

            var counts = keyed
                .GroupBy(item => item.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

            var matches = new Dictionary<string, ScimKeyMatch?>(StringComparer.Ordinal);
            foreach (var (row, key) in keyed)
            {
                plan.Keys.Add(key);
                if (!matches.TryGetValue(key, out var match))
                {
                    match = await ResolveAsync(plan, key, cancellationToken)
                        .ConfigureAwait(false);

                    matches.Add(key, match);
                }

                Classify(plan, row, key, counts[key] > 1, match);
            }

            // WHY: A complete extra file clears only fields this channel wrote, also on the users it lists, so it reads
            // the origins even when the removals are withheld.
            if (Complete && (!plan.Withheld || RunRole == Role.Extra))
            {
                try
                {
                    await ListRemovalsAsync(plan, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (ScimProtocolException error) when (IsRecordFault(error))
                {
                    // WHY: Without the complete inventory the run cannot tell what the file no longer lists, so it
                    // withholds the removals of the kind as it does for a record without a readable key.
                    plan.Withheld = true;
                    plan.Removals.Clear();
                    plan.Origins.Clear();
                }
            }

            return plan;
        }

        /// <summary>Reads the key of a record, or the error code of a record that cannot be read.</summary>
        private static (string? Key, string? Failure) ReadKey(
            ScimSourceRow row,
            ScimFileResource format
        )
        {
            if (row.Fields.ValueKind != JsonValueKind.Object)
            {
                return (null, ScimErrorKeywords.InvalidSyntax);
            }

            try
            {
                return (ScimImportPath.ReadKey(ScimJsonInput.ValidateImportObject(row.Fields), format.KeyField), null);
            }
            catch (ScimProtocolException error) when (IsRecordFault(error))
            {
                return (null, error.ScimType ?? ScimErrorKeywords.InvalidValue);
            }
        }

        /// <summary>Resolves a key, or returns null after reporting the failed search for its records.</summary>
        private async Task<ScimKeyMatch?> ResolveAsync(
            Plan plan,
            string key,
            CancellationToken cancellationToken
        )
        {
            try
            {
                return await FindAsync(plan.Format, key, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ScimProtocolException error) when (IsRecordFault(error))
            {
                plan.Failed[key] = (Classify(error), error.ScimType);

                return null;
            }
        }

        private void Classify(
            Plan plan,
            ScimSourceRow row,
            string key,
            bool duplicate,
            ScimKeyMatch? match
        )
        {
            if (match is not { } found)
            {
                plan.Withheld = true;
                var (outcome, code) = plan.Failed[key];
                Add(plan.Kind, row.Position, null, outcome, code);
            }
            else if (found.Ambiguous)
            {
                // WHY: Several resources carry the key and the run never guesses. A main source compares the stored
                // keys with the file, but an extra source cannot tell which of them the file still lists.
                plan.Withheld |= RunRole == Role.Extra;
                Add(plan.Kind, row.Position, null, ScimSourceSyncOutcome.AmbiguousTarget);
            }
            else if (duplicate)
            {
                // WHY: The key still counts as listed, so its resource is neither removed nor cleared.
                AddListed(plan, found.Id);
                Add(plan.Kind, row.Position, found.Id, ScimSourceSyncOutcome.DuplicateKey);
            }
            else if (found.Id is null
                && RunRole == Role.Extra)
            {
                Add(plan.Kind, row.Position, null, ScimSourceSyncOutcome.MissingTarget);
            }
            else
            {
                AddListed(plan, found.Id);
                if (found.Id is not null)
                {
                    plan.Ids[key] = found.Id;
                }

                plan.Rows.Add(new PlannedRow(row.Position, key, row.Fields, found.Id));
            }
        }

        private static void AddListed(
            Plan plan,
            string? id
        )
        {
            if (id is not null)
            {
                plan.Listed.Add(id);
            }
        }

        private async Task ListRemovalsAsync(
            Plan plan,
            CancellationToken cancellationToken
        )
        {
            var type = plan.Format.Type;
            if (RunRole == Role.Main)
            {
                var user = plan.Kind == ScimSourceSyncKind.User;
                var attributes = user
                    ? ScimAttributeNames.Id + "," + ScimAttributeNames.ExternalId + "," + ScimAttributeNames.Active
                    : ScimAttributeNames.Id + "," + ScimAttributeNames.ExternalId;

                var inventory = await ObserveAsync(
                        ScimAccessOperations.Search,
                        () => ScimChannelSearch.ListAsync(_calls, type, plan.Format.Key, attributes, cancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);

                plan.Inventory = inventory.Count;
                plan.Removals.AddRange(
                    inventory
                        .Select(resource => (Resource: resource, Key: plan.Format.Key.Read(resource, type)))
                        .Where(item => item.Key is null || !plan.Keys.Contains(item.Key))
                        .Where(item => !user
                            || _channel.Removal == ScimSourceRemoval.Delete
                            || item
                                .Resource[ScimAttributeNames.Active]
                                ?.GetValueKind()
                            != JsonValueKind.False)
                        .Select(item => new PlannedRemoval(IdOf(item.Resource), item.Key, []))
                        .ToList());

                return;
            }

            var origins = await ListOriginsAsync(type, cancellationToken)
                .ConfigureAwait(false);

            foreach (var origin in origins)
            {
                plan.Origins[origin.ResourceId] = origin.Fields;
            }

            if (plan.Withheld)
            {
                return;
            }

            plan.Inventory = origins.Count;
            plan.Removals.AddRange(
                origins
                    .Where(origin => !plan.Listed.Contains(origin.ResourceId) && !origin.Fields.IsEmpty)
                    .Select(origin => new PlannedRemoval(origin.ResourceId, null, origin.Fields))
                    .ToList());
        }

        /// <summary>
        ///     Lists the resources that carry fields this channel wrote, through the store's origin lookup.
        /// </summary>
        private async Task<IReadOnlyList<ScimFieldOrigins>> ListOriginsAsync(
            ScimResourceTypeDefinition type,
            CancellationToken cancellationToken
        )
        {
            var lookup = _host.Services.GetService<IScimFieldOriginLookup>()
                ?? throw new InvalidOperationException(
                    "The store records no field origins, which the complete run of an extra source clears.");

            // WHY: The inventory is the one the channel searches, so the lookup runs in the scope the channel
            // resolution gives its search, not in the scope of the host resolver alone.
            var access = await ScimChannelAccessResolver
                    .For(_host.Services, _channel.ChannelId, ScimChannelKind.File)
                    .ResolveAsync(_host.Caller, type, ScimProvisioningOperation.Search, null, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Resource not found.");

            _inventory = (access.Scope.TenantId, access.Scope.SourceId);

            return await lookup
                .ListAsync(access.Scope, type, _channel.ChannelId, cancellationToken)
                .ConfigureAwait(false);
        }

        private static string IdOf(
            JsonObject resource
        ) => resource[ScimAttributeNames.Id]
                ?.GetValue<string>()
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The search returned a resource without an id.");
    }

    /// <summary>A record with a key that occurs once in the file and selects at most one resource.</summary>
    private sealed record PlannedRow(
        long Position,
        string Key,
        JsonElement Fields,
        string? Id
    )
    {
        /// <summary>
        ///     Gets the fields the channel wrote that a complete record lacks. The write clears these and no others.
        /// </summary>
        internal ImmutableArray<ScimChannelField> Cleared { get; init; } = [];
    }

    /// <summary>
    ///     A resource the complete file no longer lists: removed by a main source under the key it had in the plan, or
    ///     cleared of the given fields by an extra source.
    /// </summary>
    private sealed record PlannedRemoval(
        string Id,
        string? Key,
        ImmutableArray<ScimChannelField> Fields
    );

    /// <summary>The records of one kind, their resolved resources and the removals of a complete run.</summary>
    private sealed class Plan
    {
        internal Plan(
            ScimFileResource format,
            ScimSourceSyncKind kind
        )
        {
            Format = format;
            Kind = kind;
        }

        internal ScimFileResource Format { get; }

        internal ScimSourceSyncKind Kind { get; }

        /// <summary>Gets every readable key of the file.</summary>
        internal HashSet<string> Keys { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the ids of the resources the file lists.</summary>
        internal HashSet<string> Listed { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the resource id of every key with exactly one resource, including created ones.</summary>
        internal Dictionary<string, string> Ids { get; } = new(StringComparer.Ordinal);

        /// <summary>
        ///     Gets the fields this channel wrote, per resource id, for a complete run of an extra source.
        /// </summary>
        internal Dictionary<string, ImmutableArray<ScimChannelField>> Origins { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the outcome and the error code of every key whose search failed.</summary>
        internal Dictionary<string, (ScimSourceSyncOutcome Outcome, string? Code)> Failed { get; } =
            new(StringComparer.Ordinal);

        internal List<PlannedRow> Rows { get; } = [];

        internal List<PlannedRemoval> Removals { get; } = [];

        /// <summary>Gets or sets the number of resources the removals of a complete run are measured against.</summary>
        internal int Inventory { get; set; }

        internal bool Withheld { get; set; }
    }
}
