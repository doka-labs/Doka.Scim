namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private sealed partial class UpdateRun
    {
        private readonly ScimRestoredFields _restored = new();
        private List<ScimFieldOriginRecord>? _originRows;
        private ScimChannelRanking _ranking = ScimChannelRanking.None;
        private IReadOnlyCollection<string>? _readers;

        /// <summary>Turns the fields a complete file states into the operations this write applies.</summary>
        private async Task ApplyOwnFieldsAsync(
            CancellationToken cancellationToken
        )
        {
            if (_scope.OwnFields is not { } own)
            {
                return;
            }

            var origins = ScimChannelState.Origins(
                await OriginRowsAsync(cancellationToken)
                    .ConfigureAwait(false));

            _publicationPatch = own.Rewrite(
                _type,
                _publicationPatch,
                JsonSerializer.SerializeToElement(CanonicalBody(_current.Snapshot.Resource, _type)),
                field => origins.TryGetValue(field, out var origin) && origin.ChannelId == _scope.ChannelId,
                id => _scope.KeyBinding?.Keys.FirstOrDefault(key => key.Id == id)
                    ?.Type.Name);
        }

        private async Task<List<ScimFieldOriginRecord>> OriginRowsAsync(
            CancellationToken cancellationToken
        ) => _originRows ??= await ScimChannelState
            .LoadOriginsAsync(_store._context, _current.Row.StorageKey, cancellationToken)
            .ConfigureAwait(false);

        /// <summary>
        ///     Refuses a different value of a lower rank, keeps the stored value against an equal value of a lower
        ///     rank and remembers the new origin of each written field.
        /// </summary>
        private async Task RankAsync(
            JsonElement previous,
            CancellationToken cancellationToken
        )
        {
            if (_scope.ChannelFields is null)
            {
                return;
            }

            var originRows = await OriginRowsAsync(cancellationToken)
                .ConfigureAwait(false);

            _ranking = ScimChannelWriteRules.Rank(
                _scope,
                _type,
                ScimChannelFieldChanges.Read(_type, previous, _fields),
                ScimChannelState.Origins(originRows),
                Submission(),
                _evaluator);

            if (_ranking.Kept.Count == 0)
            {
                return;
            }

            ScimChannelFieldRestore.Apply(_type, _previous, _desired, _ranking.Kept, _restored);
            _fields = JsonSerializer.SerializeToElement(_desired);
        }

        /// <summary>Appends operations of the store to the PATCH that the events of this write replay.</summary>
        /// <remarks>
        ///     WHY: A full event replays the recorded PATCH and is not published when the result differs, so the PATCH
        ///     also names what the store changed.
        /// </remarks>
        private void ExtendPublication(
            JsonArray operations
        )
        {
            if (operations.Count == 0)
            {
                return;
            }

            _publicationPatch = _publicationPatch.AddRange(
                ScimPatchParser.ParseElement(
                    JsonSerializer.SerializeToElement(
                        new JsonObject
                        {
                            [ScimAttributeNames.Schemas] = new JsonArray { ScimMessageUris.PatchOp },
                            [ScimMessageMembers.Operations] = operations,
                        }),
                    _type,
                    maximumOperations: operations.Count));
        }

        private ScimChannelSubmission Submission()
        {
            if (_patchResult is not null)
            {
                return ScimChannelSubmission.FromPatch(_type, _patchResult, _fields);
            }

            var replacement = _replacement
                ?? throw new InvalidOperationException("An update is a replacement or a patch.");

            return ScimChannelSubmission.FromBody(
                _type,
                JsonSerializer.SerializeToElement(CanonicalBody(replacement.WritableAttributes, _type)),
                _fields);
        }

        /// <summary>Records the origins that an unchanged write moves to the channel that resent the values.</summary>
        private void StageResentOrigins() => ScimChannelState.StageOrigins(
            _store._context,
            _session,
            _current.Row.StorageKey,
            _ranking.Origins,
            _originRows ?? []);

        /// <summary>
        ///     Records the origin of each field the channel wrote, advances the version of each channel that may read a
        ///     changed field and keeps these channels as the readers whose feeds receive the change.
        /// </summary>
        private async Task StageChannelsAsync(
            ScimResourceRecord identity,
            IReadOnlyList<string> protectedChanges,
            bool carriersChanged,
            CancellationToken cancellationToken
        )
        {
            var context = _store._context;
            var changed = ScimChannelFieldChanges
                .Read(_type, JsonSerializer.SerializeToElement(_previous), JsonSerializer.SerializeToElement(_desired))
                .Select(change => change.Field)
                .Concat(protectedChanges.Select(path => ScimChannelField.FromJournalPath(_type, path)))
                .ToHashSet();

            // WHY: A write that names no channel replaces the value of the channel that wrote it. A complete file of
            // that channel must not clear the new value as its own, so the origin ends with the value.
            var origins = _scope.ChannelFields is null
                ? changed.ToDictionary(field => field, _ => (ScimFieldOrigin?)null)
                : _ranking.Origins;

            ScimChannelState.StageOrigins(
                context,
                _session,
                identity.StorageKey,
                origins,
                await OriginRowsAsync(cancellationToken)
                    .ConfigureAwait(false));

            if (carriersChanged && ScimMembershipTarget.FieldForSchema(_type.BaseSchema.Id) is { } members)
            {
                changed.Add(new ScimChannelField(_type.BaseSchema.Id, members, true));
            }

            _readers = _scope.ChannelFields is { } fields
                ? ScimChannelWriteRules.Readers(fields, _type, changed)
                : null;

            await ScimChannelState
                .StageVersionsAsync(
                    context,
                    _session,
                    _scope,
                    [new ScimChannelChange(_type, identity, changed)],
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
