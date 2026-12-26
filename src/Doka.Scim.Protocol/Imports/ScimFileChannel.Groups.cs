namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimFileChannel
{
    private sealed partial class Run
    {
        /// <summary>
        ///     Writes the Group records with the members their keys select. A member that is a Group of the file not
        ///     created yet is added in a second pass, so nested and cyclic Groups resolve.
        /// </summary>
        internal async Task WriteGroupsAsync(
            Plan groups,
            Plan users,
            CancellationToken cancellationToken
        )
        {
            List<Deferred> deferred = [];
            foreach (var row in groups.Rows)
            {
                var index = Results.Count;
                var members = await ReadMembersAsync(groups, users, row, cancellationToken)
                    .ConfigureAwait(false);

                if (members.Failure is { } failure)
                {
                    Add(groups.Kind, row.Position, row.Id, failure, members.ErrorCode);
                    continue;
                }

                KeptMembers? kept = null;
                try
                {
                    if (members.Resolved is null)
                    {
                        kept = await KeepMembersAsync(groups, row, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                catch (ScimProtocolException error) when (IsRecordFault(error))
                {
                    Add(groups.Kind, row.Position, row.Id, Classify(error), error.ScimType);
                    continue;
                }

                var written = await WriteRowAsync(groups, row, members.Resolved, kept, cancellationToken)
                    .ConfigureAwait(false);

                var (id, outcome, code, operationId) = written;
                Add(groups.Kind, row.Position, id, outcome, code, operationId);
                if (members.Pending.Count != 0
                    && id is not null
                    && outcome is not (ScimSourceSyncOutcome.InvalidRow
                        or ScimSourceSyncOutcome.Denied
                        or ScimSourceSyncOutcome.Conflict
                        or ScimSourceSyncOutcome.MissingTarget))
                {
                    deferred.Add(new Deferred(row with { Id = id }, index, members));
                }
            }

            foreach (var group in deferred)
            {
                await CompleteAsync(groups, group, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        /// <summary>Adds the members that were Groups of the file not created at the first pass.</summary>
        private async Task CompleteAsync(
            Plan groups,
            Deferred group,
            CancellationToken cancellationToken
        )
        {
            var members = group.Members.Resolved ?? [];
            foreach (var key in group.Members.Pending)
            {
                if (!groups.Ids.TryGetValue(key, out var id))
                {
                    // WHY: The first pass committed the Group without this member; the committed state stays and
                    // the report names the record for a corrected run.
                    Results[group.Index] = Results[group.Index] with
                    {
                        Outcome = ScimSourceSyncOutcome.MissingMember,
                    };

                    return;
                }

                members.Add(Member(id));
            }

            var second = await WriteRowAsync(groups, group.Row, members, null, cancellationToken)
                .ConfigureAwait(false);

            // WHY: The first pass already reported the record as created or updated, which stays true.
            var first = Results[group.Index];
            Results[group.Index] = first with
            {
                Outcome = second.Outcome is ScimSourceSyncOutcome.Updated or ScimSourceSyncOutcome.Unchanged
                    ? first.Outcome
                    : second.Outcome,
                ErrorCode = second.ErrorCode,
                OperationId = second.OperationId ?? first.OperationId,
            };
        }

        /// <summary>
        ///     Resolves the member keys of a Group record into SCIM members, or returns no members when the record
        ///     keeps the members of its Group.
        /// </summary>
        private async Task<Members> ReadMembersAsync(
            Plan groups,
            Plan users,
            PlannedRow row,
            CancellationToken cancellationToken
        )
        {
            var field = groups.Format.MemberKeysField;
            if (field.IsEmpty
                || !ScimImportPath.TryRead(row.Fields, field, out var keys)
                || keys.ValueKind == JsonValueKind.Null)
            {
                // WHY: A change file often lists a Group only to rename it, so absent member keys keep the members.
                return Complete && !field.IsEmpty
                    ? new Members([], [], null)
                    : new Members(null, [], null);
            }

            if (keys.ValueKind != JsonValueKind.Array
                || keys
                    .EnumerateArray()
                    .Any(key => ScimImportPath.ReadKey(key, []) is null))
            {
                return new Members(null, [], ScimSourceSyncOutcome.InvalidRow, ScimErrorKeywords.InvalidValue);
            }

            var resolved = new JsonArray();
            List<string> pending = [];
            foreach (var key in keys
                .EnumerateArray()
                .Select(key => ScimImportPath.ReadKey(key, []) ?? string.Empty)
                .ToList())
            {
                var member = await ResolveMemberAsync(groups, users, key, cancellationToken)
                    .ConfigureAwait(false);

                if (member.Failure is { } failure)
                {
                    return new Members(null, [], failure, member.ErrorCode);
                }

                if (member.Id is { } id)
                {
                    resolved.Add(Member(id));
                }
                else
                {
                    pending.Add(key);
                }
            }

            return new Members(resolved, pending, null);
        }

        /// <summary>
        ///     Resolves a member key through the key of the Users, then through the key of the Groups. A key of a
        ///     Group of the file that does not exist yet is pending.
        /// </summary>
        private async Task<(string? Id, ScimSourceSyncOutcome? Failure, string? ErrorCode)> ResolveMemberAsync(
            Plan groups,
            Plan users,
            string key,
            CancellationToken cancellationToken
        )
        {
            foreach (var plan in new[] { users, groups })
            {
                if (plan.Ids.TryGetValue(key, out var known))
                {
                    return (known, null, null);
                }

                if (plan == groups
                    && plan.Keys.Contains(key))
                {
                    return (null, null, null);
                }

                ScimKeyMatch match;
                try
                {
                    match = await FindAsync(plan.Format, key, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (ScimProtocolException error) when (IsRecordFault(error))
                {
                    return (null, Classify(error), error.ScimType);
                }

                if (match.Ambiguous)
                {
                    return (null, ScimSourceSyncOutcome.AmbiguousTarget, null);
                }

                if (match.Id is { } id)
                {
                    return (id, null, null);
                }
            }

            return (null, ScimSourceSyncOutcome.MissingMember, null);
        }

        /// <summary>
        ///     Reads the members a main source keeps on a stored Group, with the version the replacement must still
        ///     match; another writer in between makes the replacement fail instead of dropping its members.
        /// </summary>
        /// <remarks>The read selects the whole representation, whose version the replacement compares.</remarks>
        private async Task<KeptMembers?> KeepMembersAsync(
            Plan groups,
            PlannedRow row,
            CancellationToken cancellationToken
        )
        {
            if (RunRole != Role.Main
                || (row.Id ?? groups.Ids.GetValueOrDefault(row.Key)) is not { } id)
            {
                return null;
            }

            var read = await ExecuteAsync(groups.Format.Type, ScimHttpMethods.Get, id, null, cancellationToken)
                .ConfigureAwait(false);

            var members = new JsonArray(
                (ScimChannelDocument
                        .Read(read)[ScimAttributeNames.Members] as JsonArray
                    ?? [])
                .OfType<JsonObject>()
                .Select(member => member[ScimAttributeNames.Value]
                    ?.GetValue<string>())
                .OfType<string>()
                .Select(value => (JsonNode?)Member(value))
                .ToArray());

            return new KeptMembers(
                members,
                new ScimConditionFields([read.Representation?.EntityTag], null, null, null));
        }

        private static JsonObject Member(
            string id
        ) => new() { [ScimAttributeNames.Value] = id };
    }

    /// <summary>
    ///     The members of a Group record: resolved members or null to keep them, keys of Groups of the file still
    ///     to be created, or the outcome that stops the record.
    /// </summary>
    private sealed record Members(
        JsonArray? Resolved,
        List<string> Pending,
        ScimSourceSyncOutcome? Failure,
        string? ErrorCode = null
    );

    /// <summary>The stored members a main source keeps, and the version the replacement must still match.</summary>
    private sealed record KeptMembers(
        JsonArray Stored,
        ScimConditionFields Conditions
    );

    /// <summary>A written Group record whose pending members the second pass adds.</summary>
    private sealed record Deferred(
        PlannedRow Row,
        int Index,
        Members Members
    );
}
