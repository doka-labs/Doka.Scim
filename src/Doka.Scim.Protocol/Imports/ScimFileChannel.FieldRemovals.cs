namespace Doka.Scim.Protocol.Importing;

public sealed partial class ScimFileChannel
{
    // WHY: The digest names what a release allows, so its form has a version of its own.
    private const string DigestForm = "Doka.Scim.FieldRemovals.v1";

    private sealed partial class Run
    {
        /// <summary>
        ///     Adds the fields of the channel that each record of a complete extra file lacks to its plan, and counts
        ///     the planned removals per field before anything is written.
        /// </summary>
        internal async Task<FieldRemovals> PlanFieldRemovalsAsync(
            Plan users,
            Plan? groups,
            CancellationToken cancellationToken
        )
        {
            if (!Complete
                || RunRole != Role.Extra)
            {
                return FieldRemovals.None;
            }

            await PlanClearedAsync(users, null, cancellationToken)
                .ConfigureAwait(false);

            if (groups is null)
            {
                return Count([users]);
            }

            await PlanClearedAsync(groups, users, cancellationToken)
                .ConfigureAwait(false);

            return Count([users, groups]);
        }

        private async Task PlanClearedAsync(
            Plan plan,
            Plan? users,
            CancellationToken cancellationToken
        )
        {
            for (var index = 0; index < plan.Rows.Count; index++)
            {
                var row = plan.Rows[index];
                if (row.Id is not { } id
                    || !plan.Origins.TryGetValue(id, out var own))
                {
                    continue;
                }

                ImmutableArray<ScimChannelField> cleared;
                try
                {
                    cleared =
                    [
                        .. plan.Format.Map.Omitted(ScimJsonInput.ValidateImportObject(row.Fields), own),
                        .. users is null
                            ? []
                            : await OmittedMembersAsync(plan, users, row, own, cancellationToken)
                                .ConfigureAwait(false),
                    ];
                }
                catch (ScimProtocolException error) when (IsRecordFault(error))
                {
                    // WHY: The write of this record fails with the same error and changes nothing, so the record has
                    // nothing to clear.
                    continue;
                }

                plan.Rows[index] = row with { Cleared = cleared };
            }
        }

        /// <summary>Lists the own member fields of a Group whose members the record does not name.</summary>
        private async Task<IReadOnlyList<ScimChannelField>> OmittedMembersAsync(
            Plan groups,
            Plan users,
            PlannedRow row,
            ImmutableArray<ScimChannelField> own,
            CancellationToken cancellationToken
        )
        {
            var fields = own
                .Where(field => ScimChannelElements.AttributePath(field.Path) == ScimAttributeNames.Members)
                .ToList();

            if (fields.Count == 0
                || groups.Format.MemberKeysField.IsEmpty)
            {
                return [];
            }

            var members = await ReadMembersAsync(groups, users, row, cancellationToken)
                .ConfigureAwait(false);

            if (members.Failure is not null
                || !groups.Format.Type.BaseSchema.TryGetAttribute(ScimAttributeNames.Members, out var attribute))
            {
                return [];
            }

            var named = members
                .Keys
                .Where(key => !key.IsAbsent)
                .Select(key => key.Type.Name)
                .Concat(members.Pending.Select(_ => groups.Format.Type.Name))
                .Select(type => ScimChannelElements.FieldPath(attribute, ScimChannelElements.Key(attribute, type)))
                .ToHashSet(StringComparer.Ordinal);

            return fields
                .Where(field => !named.Contains(field.Path))
                .ToList();
        }

        /// <summary>Counts each resource at most once per field, with all type values of a list as one field.</summary>
        private FieldRemovals Count(
            IReadOnlyList<Plan> plans
        )
        {
            var removals = ImmutableArray.CreateBuilder<ScimFieldRemoval>();
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Append(digest, DigestForm, _inventory.Tenant, _inventory.Source, _channel.ChannelId);
            foreach (var plan in plans)
            {
                var planned = plan
                    .Rows
                    .Where(row => row.Id is not null && !row.Cleared.IsEmpty)
                    .Select(row => (Id: row.Id ?? string.Empty, Fields: row.Cleared))
                    .Concat(plan.Removals.Select(removal => (removal.Id, removal.Fields)))
                    .OrderBy(resource => resource.Id, StringComparer.Ordinal)
                    .ToList();

                foreach (var (id, fields) in planned)
                {
                    Append(
                        digest,
                        [
                            plan.Kind.ToString(),
                            id,
                            .. fields
                                .Select(field => field.SchemaId + ":" + field.Path)
                                .Order(StringComparer.Ordinal),
                        ]);
                }

                var carriers = PerField(plan.Format.Type, plan.Origins.Values);
                removals.AddRange(
                    PerField(plan.Format.Type, planned.Select(resource => resource.Fields))
                        .OrderBy(field => field.Key, StringComparer.Ordinal)
                        .Select(field => new ScimFieldRemoval(plan.Kind, field.Key, field.Value, carriers[field.Key])
                        {
                            Exceeded = Exceeds(field.Value, carriers[field.Key]),
                        })
                        .ToList());
            }

            return removals.Count == 0
                ? FieldRemovals.None
                : new FieldRemovals(removals.ToImmutable(), Convert.ToHexStringLower(digest.GetHashAndReset()));
        }

        private static Dictionary<string, int> PerField(
            ScimResourceTypeDefinition type,
            IEnumerable<ImmutableArray<ScimChannelField>> resources
        ) => resources
            .SelectMany(fields => fields
                .Select(field => (field.SchemaId == type.BaseSchema.Id
                        ? string.Empty
                        : field.SchemaId + ":")
                    + ScimChannelElements.AttributePath(field.Path))
                .Distinct(StringComparer.Ordinal))
            .CountBy(field => field, StringComparer.Ordinal)
            .ToDictionary(StringComparer.Ordinal);

        // WHY: The share is a decimal fraction, which binary arithmetic can round below the exact limit.
        private bool Exceeds(
            int planned,
            int carriers
        ) => carriers >= _channel.FieldSafeguardMinimum
            && planned > (decimal)_channel.MaximumFieldRemovalShare * carriers;

        private static void Append(
            IncrementalHash digest,
            params string[] parts
        ) => digest.AppendData(JsonSerializer.SerializeToUtf8Bytes(parts));
    }

    /// <summary>The planned removals per field and the digest of their plan.</summary>
    private sealed record FieldRemovals(
        ImmutableArray<ScimFieldRemoval> Fields,
        string Digest
    )
    {
        internal static FieldRemovals None { get; } = new([], string.Empty);
    }
}
