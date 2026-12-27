namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimFileChannel
{
    private sealed partial class Run
    {
        /// <summary>Writes every planned record of a kind without members.</summary>
        internal async Task WriteAsync(
            Plan plan,
            CancellationToken cancellationToken
        )
        {
            foreach (var row in plan.Rows)
            {
                var written = await WriteRowAsync(plan, row, null, null, [], cancellationToken)
                    .ConfigureAwait(false);

                Add(
                    plan.Kind,
                    row.Position,
                    written.Id,
                    written.Outcome,
                    written.ErrorCode,
                    written.OperationId,
                    written.KeptFields);
            }
        }

        /// <summary>
        ///     Writes one record: a main source creates or replaces its resource, an extra source patches the fields
        ///     of its map.
        /// </summary>
        /// <param name="plan">The plan of the record's kind.</param>
        /// <param name="row">The record.</param>
        /// <param name="members">The members a Group record sets, or null when it keeps its members.</param>
        /// <param name="kept">The current state of a Group whose members a main source keeps, or null.</param>
        /// <param name="memberKeys">The keys that selected the members the record sets.</param>
        /// <param name="cancellationToken">Cancels the write.</param>
        private async Task<Written> WriteRowAsync(
            Plan plan,
            PlannedRow row,
            JsonArray? members,
            KeptMembers? kept,
            IReadOnlyList<ScimKeyExpectation> memberKeys,
            CancellationToken cancellationToken
        )
        {
            var id = row.Id ?? plan.Ids.GetValueOrDefault(row.Key);
            var write = new ScimFileWrite(_host.RunId, row.Position);
            var own = OwnFieldsOf(row.Cleared);
            Write = write;
            try
            {
                var (writtenId, outcome) = RunRole == Role.Main
                    ? await ReplaceAsync(
                            plan,
                            row,
                            id,
                            members,
                            kept,
                            memberKeys,
                            cancellationToken)
                        .ConfigureAwait(false)
                    : await PatchAsync(
                            plan,
                            row,

                            // WHY: The planning reports a key without a resource as MissingTarget for an extra
                            // source, which cannot create, so every record it plans selects a resource.
                            id
                            ?? throw new InvalidOperationException(
                                "An extra source planned a record without a resource."),
                            members,
                            memberKeys,
                            own,
                            cancellationToken)
                        .ConfigureAwait(false);

                return new Written(writtenId, outcome, null, write.OperationId)
                {
                    KeptFields = own?.Kept ?? 0,
                };
            }
            catch (ScimProtocolException error) when (IsRecordFault(error))
            {
                return new Written(id, Classify(error), error.ScimType, write.OperationId);
            }
            finally
            {
                Write = null;
            }
        }

        /// <summary>Creates the resource of a main source record, or replaces it with the record.</summary>
        private async Task<(string? Id, ScimSourceSyncOutcome Outcome)> ReplaceAsync(
            Plan plan,
            PlannedRow row,
            string? id,
            JsonArray? members,
            KeptMembers? kept,
            IReadOnlyList<ScimKeyExpectation> memberKeys,
            CancellationToken cancellationToken
        )
        {
            var format = plan.Format;
            var resource = format.Map.CreateResource(ScimJsonInput.ValidateImportObject(row.Fields), false);
            format.Key.Set(resource, format.Type, row.Key);
            if ((members ?? kept?.Stored) is { } list)
            {
                resource[ScimAttributeNames.Members] = list.DeepClone();
            }

            if (id is null)
            {
                try
                {
                    // WHY: The claim makes the store refuse a second creation of the key, which the key search of
                    // the plan cannot prevent while a concurrent run or the REST channel creates the same key. The
                    // claim has the form of the REST channel, so both channels claim one key alike.
                    var created = await ExecuteAsync(
                            format.Type,
                            ScimHttpMethods.Post,
                            null,
                            resource,
                            cancellationToken,
                            creationClaim: JsonSerializer.Serialize(
                                new[] { format.Type.Endpoint, format.Key.Path, row.Key }),
                            keyBinding: Binding(format, row.Key, null, memberKeys))
                        .ConfigureAwait(false);

                    var createdId = WrittenId(created);
                    plan.Ids[row.Key] = createdId;
                    plan.Listed.Add(createdId);

                    return (createdId, ScimSourceSyncOutcome.Created);
                }
                catch (ScimProtocolException error) when (error is
                    {
                        Status: ScimHttpStatusCodes.Conflict,
                        ScimType: ScimErrorKeywords.Uniqueness,
                    })
                {
                    // WHY: The creation that lost replaces the resource of the winner, as the record would have
                    // done had its key search found it.
                    var winner = await FindAsync(format, row.Key, cancellationToken)
                        .ConfigureAwait(false);

                    if (winner is not { Ambiguous: false, Id: { } found })
                    {
                        throw;
                    }

                    id = found;
                    plan.Ids[row.Key] = found;
                    plan.Listed.Add(found);
                }
            }

            var replaced = await ExecuteAsync(
                    format.Type,
                    ScimHttpMethods.Put,
                    id,
                    resource,
                    cancellationToken,
                    kept?.Conditions,
                    keptValues: members is null
                        ? ScimKeptValues.Members(_ => true)
                        : null,
                    keyBinding: Binding(format, row.Key, id, memberKeys))
                .ConfigureAwait(false);

            return (id, replaced.Write?.Unchanged == true
                ? ScimSourceSyncOutcome.Unchanged
                : ScimSourceSyncOutcome.Updated);
        }

        /// <summary>Patches the fields of an extra source record, and the members it sets.</summary>
        private async Task<(string? Id, ScimSourceSyncOutcome Outcome)> PatchAsync(
            Plan plan,
            PlannedRow row,
            string id,
            JsonArray? members,
            IReadOnlyList<ScimKeyExpectation> memberKeys,
            ScimOwnFields? own,
            CancellationToken cancellationToken
        )
        {
            var operations = new JsonArray();
            plan.Format.Map.AddOperations(ScimJsonInput.ValidateImportObject(row.Fields), false, operations, null);

            // WHY: A record of a complete file is the state of the channel's own fields, so a field it lacks or leaves
            // empty is removed, but only where this channel wrote the value stored right now, which the store decides.
            // A record of a changes file removes what it states as empty, as a SCIM PATCH does.
            if (own is not null)
            {
                foreach (var removal in operations
                    .OfType<JsonObject>()
                    .Where(IsRemoval)
                    .ToArray())
                {
                    operations.Remove(removal);
                }
            }

            if (members is not null
                && (own is null || members.Count > 0))
            {
                operations.Add(Operation(ScimPatchOperations.Replace, ScimAttributeNames.Members, members));
            }

            return (id, await PatchAsync(
                    plan.Format,
                    id,
                    operations,
                    Binding(plan.Format, row.Key, id, memberKeys),
                    cancellationToken,
                    own: own)
                .ConfigureAwait(false));
        }

        /// <summary>Gets what a complete record or its absence states about the own fields, or null.</summary>
        private ScimOwnFields? OwnFieldsOf(
            ImmutableArray<ScimChannelField> cleared
        ) => Complete && RunRole == Role.Extra
            ? new ScimOwnFields(cleared)
            : null;

        /// <summary>Binds a write to the key of its record and to the keys of the members it sets.</summary>
        private static ScimKeyBinding Binding(
            ScimFileResource format,
            string key,
            string? id,
            IReadOnlyList<ScimKeyExpectation> memberKeys
        ) => new(
            memberKeys
                .Prepend(new ScimKeyExpectation(format.Type, format.Key, key, id))

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());

        /// <summary>Gets whether an operation removes a value or replaces a list with an empty one.</summary>
        private static bool IsRemoval(
            JsonObject operation
        ) => operation[ScimMessageMembers.Op]
                ?.GetValue<string>()
            == ScimPatchOperations.Remove
            || operation[ScimMessageMembers.Value] is JsonArray { Count: 0 };

        /// <summary>Runs one PATCH and reports whether it changed the resource.</summary>
        private async Task<ScimSourceSyncOutcome> PatchAsync(
            ScimFileResource format,
            string id,
            JsonArray operations,
            ScimKeyBinding keyBinding,
            CancellationToken cancellationToken,
            ScimSourceSyncOutcome changed = ScimSourceSyncOutcome.Updated,
            ScimOwnFields? own = null
        )
        {
            if (operations.Count == 0
                && own is not { IsEmpty: false })
            {
                return ScimSourceSyncOutcome.Unchanged;
            }

            var patch = operations.Count == 0
                ? null
                : new JsonObject
                {
                    [ScimAttributeNames.Schemas] = new JsonArray { ScimMessageUris.PatchOp },
                    [ScimMessageMembers.Operations] = operations,
                };

            var outcome = await ExecuteAsync(
                    format.Type,
                    ScimHttpMethods.Patch,
                    id,
                    patch,
                    cancellationToken,
                    keptValues: ScimKeptValues.Patch(format.Map.ReferencesByValue, _ => false),
                    keyBinding: keyBinding,
                    ownFields: own)
                .ConfigureAwait(false);

            return outcome.Write?.Unchanged == true
                ? ScimSourceSyncOutcome.Unchanged
                : changed;
        }

        private static JsonObject Operation(
            string op,
            string path,
            JsonNode? value
        )
        {
            var operation = new JsonObject
            {
                [ScimMessageMembers.Op] = op,
                [ScimMessageMembers.Path] = path,
            };

            if (value is not null)
            {
                operation[ScimMessageMembers.Value] = value.DeepClone();
            }

            return operation;
        }

        private static string WrittenId(
            ScimResourceOperationOutcome outcome
        ) => outcome.Write?.Id
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.InternalServerError,
                null,
                "The write returned no resource id.");

        /// <summary>
        ///     Removes every resource of a complete main source run, or clears the fields of an extra source.
        /// </summary>
        internal async Task RemoveAsync(
            Plan plan,
            ScimSourceRemoval removal,
            CancellationToken cancellationToken
        )
        {
            var format = plan.Format;
            var listed = new ScimListedKeys(format.Key, plan.Keys);
            foreach (var resource in plan.Removals)
            {
                // WHY: A main source removes what has the planned key and what nobody else changed since the plan. An
                // extra source clears what the file does not list, also when the key changed to another one the file
                // does not list either.
                var keyBinding = new ScimKeyBinding(
                    [],
                    RunRole == Role.Extra
                        ? ScimRemovalBasis.Unlisted(format.Type, format.Key, listed)
                        : ScimRemovalBasis.Unchanged(
                            format.Type,
                            format.Key,
                            resource.Key,
                            new ScimPlannedRevision(resource.Revision, Operations)));

                ScimSourceSyncOutcome outcome;
                string? code = null;
                var write = new ScimFileWrite(_host.RunId, null);
                var own = OwnFieldsOf(resource.Fields);
                Write = write;
                try
                {
                    outcome = RunRole == Role.Extra
                        ? await PatchAsync(
                                format,
                                resource.Id,
                                [],
                                keyBinding,
                                cancellationToken,
                                ScimSourceSyncOutcome.Cleared,
                                own)
                            .ConfigureAwait(false)
                        : await RemoveAsync(format, resource.Id, removal, keyBinding, cancellationToken)
                            .ConfigureAwait(false);
                }
                catch (ScimProtocolException error) when (IsRecordFault(error))
                {
                    outcome = Classify(error);
                    code = error.ScimType;
                }
                finally
                {
                    Write = null;
                }

                Add(
                    plan.Kind,
                    null,
                    resource.Id,
                    outcome,
                    code,
                    write.OperationId,
                    own?.Kept ?? 0);
            }
        }

        private async Task<ScimSourceSyncOutcome> RemoveAsync(
            ScimFileResource format,
            string id,
            ScimSourceRemoval removal,
            ScimKeyBinding keyBinding,
            CancellationToken cancellationToken
        )
        {
            if (removal == ScimSourceRemoval.Delete
                || format.Type.BaseSchema.Id != ScimIdentitySchemas.User.Id)
            {
                await ExecuteAsync(
                        format.Type,
                        ScimHttpMethods.Delete,
                        id,
                        null,
                        cancellationToken,
                        keyBinding: keyBinding)
                    .ConfigureAwait(false);

                return ScimSourceSyncOutcome.Deleted;
            }

            return await PatchAsync(
                    format,
                    id,
                    [Operation(ScimPatchOperations.Replace, ScimAttributeNames.Active, JsonValue.Create(false))],
                    keyBinding,
                    cancellationToken,
                    ScimSourceSyncOutcome.Deactivated)
                .ConfigureAwait(false);
        }
    }

    /// <summary>The outcome of one record, with the error code of a refusal and the operation of a write.</summary>
    private sealed record Written(
        string? Id,
        ScimSourceSyncOutcome Outcome,
        string? ErrorCode,
        string? OperationId
    )
    {
        /// <summary>Gets the number of planned fields the write left to their new writer.</summary>
        internal int KeptFields { get; init; }
    }
}
