namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimFileChannel
{
    private sealed partial class Run
    {
        private static StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;

        /// <summary>Writes every planned record of a kind without members.</summary>
        internal async Task WriteAsync(
            Plan plan,
            CancellationToken cancellationToken
        )
        {
            foreach (var row in plan.Rows)
            {
                var written = await WriteRowAsync(plan, row, null, null, cancellationToken)
                    .ConfigureAwait(false);

                Add(plan.Kind, row.Position, written.Id, written.Outcome, written.ErrorCode, written.OperationId);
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
        /// <param name="cancellationToken">Cancels the write.</param>
        private async Task<Written> WriteRowAsync(
            Plan plan,
            PlannedRow row,
            JsonArray? members,
            KeptMembers? kept,
            CancellationToken cancellationToken
        )
        {
            var id = row.Id ?? plan.Ids.GetValueOrDefault(row.Key);
            var write = new ScimFileWrite(_host.RunId, row.Position);
            Write = write;
            try
            {
                var (writtenId, outcome) = RunRole == Role.Main
                    ? await ReplaceAsync(plan, row, id, members, kept, cancellationToken)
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
                            cancellationToken)
                        .ConfigureAwait(false);

                return new Written(writtenId, outcome, null, write.OperationId);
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
                                new[] { format.Type.Endpoint, format.Key.Path, row.Key }))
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
                        : null)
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
            CancellationToken cancellationToken
        )
        {
            var operations = new JsonArray();

            // WHY: A record of a complete file is the state of the channel's own fields, so a field it lacks or leaves
            // empty is removed, but only where this channel wrote the current value. A record of a changes file
            // leaves a field it lacks unchanged, as a SCIM PATCH does.
            plan.Format.Map.AddOperations(ScimJsonInput.ValidateImportObject(row.Fields), Complete, operations, null);

            if (Complete)
            {
                var own = plan.Origins.GetValueOrDefault(id, []);
                foreach (var removal in operations
                    .OfType<JsonObject>()
                    .Where(operation => IsRemoval(operation) && !own.Contains(PathOf(operation), PathComparer))
                    .ToArray())
                {
                    operations.Remove(removal);
                }
            }

            if (members is not null)
            {
                operations.Add(Operation(ScimPatchOperations.Replace, ScimAttributeNames.Members, members));
            }

            return (id, await PatchAsync(plan.Format, id, operations, cancellationToken)
                .ConfigureAwait(false));
        }

        private static bool IsRemoval(
            JsonObject operation
        ) => operation[ScimMessageMembers.Op]
                ?.GetValue<string>()
            == ScimPatchOperations.Remove;

        private static string PathOf(
            JsonObject operation
        ) => operation[ScimMessageMembers.Path]
                ?.GetValue<string>()
            ?? string.Empty;

        /// <summary>Runs one PATCH and reports whether it changed the resource.</summary>
        private async Task<ScimSourceSyncOutcome> PatchAsync(
            ScimFileResource format,
            string id,
            JsonArray operations,
            CancellationToken cancellationToken,
            ScimSourceSyncOutcome changed = ScimSourceSyncOutcome.Updated
        )
        {
            if (operations.Count == 0)
            {
                return ScimSourceSyncOutcome.Unchanged;
            }

            var patch = new JsonObject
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
                    keptValues: ScimKeptValues.Patch(format.Map.ReferencesByValue, _ => false))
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
            foreach (var resource in plan.Removals)
            {
                ScimSourceSyncOutcome outcome;
                string? code = null;
                var write = new ScimFileWrite(_host.RunId, null);
                Write = write;
                try
                {
                    outcome = RunRole == Role.Extra
                        ? await PatchAsync(
                                plan.Format,
                                resource.Id,
                                new JsonArray(
                                    resource
                                        .Paths
                                        .Select(path => (JsonNode?)Operation(ScimPatchOperations.Remove, path, null))

                                        // WHY: The fluent chain stays an explicit materialization instead of a spread.
                                        // ReSharper disable once UseCollectionExpression
                                        .ToArray()),
                                cancellationToken,
                                ScimSourceSyncOutcome.Cleared)
                            .ConfigureAwait(false)
                        : await RemoveAsync(plan.Format, resource.Id, removal, cancellationToken)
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

                Add(plan.Kind, null, resource.Id, outcome, code, write.OperationId);
            }
        }

        private async Task<ScimSourceSyncOutcome> RemoveAsync(
            ScimFileResource format,
            string id,
            ScimSourceRemoval removal,
            CancellationToken cancellationToken
        )
        {
            if (removal == ScimSourceRemoval.Delete
                || format.Type.BaseSchema.Id != ScimIdentitySchemas.User.Id)
            {
                await ExecuteAsync(format.Type, ScimHttpMethods.Delete, id, null, cancellationToken)
                    .ConfigureAwait(false);

                return ScimSourceSyncOutcome.Deleted;
            }

            return await PatchAsync(
                    format,
                    id,
                    [Operation(ScimPatchOperations.Replace, ScimAttributeNames.Active, JsonValue.Create(false))],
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
    );
}
