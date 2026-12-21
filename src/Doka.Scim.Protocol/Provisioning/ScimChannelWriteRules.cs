namespace Doka.Scim.Protocol.Provisioning;

/// <summary>
///     Applies the configured rank per field to a write of a channel and names the channels whose view a write
///     changes.
/// </summary>
/// <remarks>
///     A higher rank always overwrites. A lower rank writes a field only when it is empty or when its value comes from
///     an equal or lower rank; within one rank the last writer wins. A lower rank that sends a value equal by the
///     characteristics of the attribute is accepted and writes nothing. A field without a rank has one writing
///     channel, so its last writer wins.
/// </remarks>
internal static class ScimChannelWriteRules
{
    /// <summary>
    ///     Refuses a different value of a lower rank with 403, keeps the stored value against an equal value of a lower
    ///     rank, and returns the new origin of every other changed field and of every resent field whose stored value
    ///     a higher or equal rank sent again.
    /// </summary>
    internal static ScimChannelRanking Rank(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        IReadOnlyList<ScimChannelFieldChange> changes,
        IReadOnlyDictionary<ScimChannelField, ScimFieldOrigin> origins,
        IReadOnlyList<ScimChannelFieldChange> submitted
    )
    {
        if (scope is not { ChannelId: { } channel, ChannelFields: { } fields })
        {
            return ScimChannelRanking.None;
        }

        var result = new Dictionary<ScimChannelField, ScimFieldOrigin?>();
        var kept = new List<ScimChannelFieldChange>();
        foreach (var change in changes)
        {
            if (!change.Writable)
            {
                continue;
            }

            var own = fields.Rank(channel, type, change.Field.SchemaId, change.Field.Path);
            if (ScimChannelFieldChanges.Assigned(change.Before)
                && origins.TryGetValue(change.Field, out var origin)
                && origin.ChannelId != channel
                && own < origin.Rank)
            {
                if (change.Differs)
                {
                    throw new ScimChannelRankRefusal();
                }

                kept.Add(change);
                continue;
            }

            result[change.Field] = ScimChannelFieldChanges.Assigned(change.After)
                ? new ScimFieldOrigin(channel, own)
                : null;
        }

        foreach (var resent in submitted)
        {
            // WHY: An equal value of a field the channel may not write is accepted without a write, so it must not
            // take over the origin either.
            if (!resent.Writable
                || !ScimChannelFieldChanges.Assigned(resent.After)
                || changes.Any(change => change.Field == resent.Field)
                || !fields.CanWrite(channel, type, resent.Field.SchemaId, resent.Field.Path))
            {
                continue;
            }

            var own = fields.Rank(channel, type, resent.Field.SchemaId, resent.Field.Path);
            if (!(origins.TryGetValue(resent.Field, out var origin)
                && origin.ChannelId != channel
                && own < origin.Rank))
            {
                result[resent.Field] = new ScimFieldOrigin(channel, own);
            }
        }

        return new ScimChannelRanking(result, kept);
    }

    /// <summary>Lists the configured channels that may read at least one of the changed fields.</summary>
    internal static IReadOnlyList<string> Readers(
        IScimChannelFields fields,
        ScimResourceTypeDefinition type,
        IReadOnlyCollection<ScimChannelField> changed
    ) => fields
        .Channels
        .Where(channel => changed.Any(field => field.AnyPart
            ? fields.CanReadAny(channel, type, field.SchemaId, field.Path)
            : fields.CanRead(channel, type, field.SchemaId, field.Path)))
        .ToList();
}
