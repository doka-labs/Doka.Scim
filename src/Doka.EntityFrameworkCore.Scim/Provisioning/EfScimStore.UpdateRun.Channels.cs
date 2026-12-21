namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private sealed partial class UpdateRun
    {
        private List<ScimFieldOriginRecord> _originRows = [];
        private ScimChannelRanking _ranking = ScimChannelRanking.None;
        private IReadOnlyCollection<string>? _readers;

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

            _originRows = await ScimChannelState
                .LoadOriginsAsync(_store._context, _current.Row.StorageKey, cancellationToken)
                .ConfigureAwait(false);

            _ranking = ScimChannelWriteRules.Rank(
                _scope,
                _type,
                ScimChannelFieldChanges.Read(_type, previous, _fields),
                ScimChannelState.Origins(_originRows),
                _replacement is null
                    ? ScimChannelSubmission.FromPatch(_type, _publicationPatch, _fields)
                    : ScimChannelSubmission.FromBody(
                        _type,
                        JsonSerializer.SerializeToElement(CanonicalBody(_replacement.WritableAttributes, _type))));

            if (_ranking.Kept.Count == 0)
            {
                return;
            }

            foreach (var kept in _ranking.Kept)
            {
                ScimChannelFieldRestore.Apply(_type, _desired, kept);
            }

            _fields = JsonSerializer.SerializeToElement(_desired);
        }

        /// <summary>Records the origins that an unchanged write moves to the channel that resent the values.</summary>
        private void StageResentOrigins() => ScimChannelState.StageOrigins(
            _store._context,
            _session,
            _current.Row.StorageKey,
            _ranking.Origins,
            _originRows);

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
            ScimChannelState.StageOrigins(context, _session, identity.StorageKey, _ranking.Origins, _originRows);
            var changed = ScimChannelFieldChanges
                .Read(_type, JsonSerializer.SerializeToElement(_previous), JsonSerializer.SerializeToElement(_desired))
                .Select(change => change.Field)
                .Concat(protectedChanges.Select(path => ScimChannelField.FromJournalPath(_type, path)))
                .ToHashSet();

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
