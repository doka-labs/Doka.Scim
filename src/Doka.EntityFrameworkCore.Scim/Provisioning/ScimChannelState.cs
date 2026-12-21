namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reads and stages the field origins and the channel versions of one resource.</summary>
internal static class ScimChannelState
{
    /// <summary>Loads and tracks the origins of the fields of one resource.</summary>
    /// <remarks>
    ///     WHY: The host may configure its context without tracking, and the staged origins change these rows, so
    ///     every load of channel state tracks its rows explicitly.
    /// </remarks>
    internal static Task<List<ScimFieldOriginRecord>> LoadOriginsAsync(
        DbContext context,
        string storageKey,
        CancellationToken cancellationToken
    ) => context
        .Set<ScimFieldOriginRecord>()
        .AsTracking()
        .Where(row => row.StorageKey == storageKey)
        .ToListAsync(cancellationToken);

    internal static Dictionary<ScimChannelField, ScimFieldOrigin> Origins(
        IEnumerable<ScimFieldOriginRecord> rows
    ) => rows.ToDictionary(
        row => new ScimChannelField(row.SchemaId, row.Field),
        row => new ScimFieldOrigin(row.ChannelId, row.Rank));

    /// <summary>
    ///     Records the new origin of each written field and removes the origin of each cleared field, given the
    ///     tracked origins of the resource.
    /// </summary>
    internal static void StageOrigins(
        DbContext context,
        ScimCreateSession session,
        string storageKey,
        IReadOnlyDictionary<ScimChannelField, ScimFieldOrigin?> origins,
        IReadOnlyList<ScimFieldOriginRecord> existing
    )
    {
        foreach (var (field, origin) in origins)
        {
            var key = ScimIdentityReservation.KeyFor(field.SchemaId, field.Path, string.Empty);
            var row = existing.FirstOrDefault(item => item.FieldKey == key);
            if (origin is null)
            {
                if (row is not null)
                {
                    session.Approve(context.Remove(row));
                }

                continue;
            }

            if (row is null)
            {
                session.Approve(
                    context.Add(
                        new ScimFieldOriginRecord
                        {
                            StorageKey = storageKey,
                            FieldKey = key,
                            SchemaId = field.SchemaId,
                            Field = field.Path,
                            ChannelId = origin.ChannelId,
                            Rank = origin.Rank,
                        }));

                continue;
            }

            row.ChannelId = origin.ChannelId;
            row.Rank = origin.Rank;
            var entry = context.Entry(row);
            entry.DetectChanges();
            session.Approve(entry);
        }
    }

    /// <summary>
    ///     Advances the version of every channel that may read a changed field of each resource, with one query for
    ///     all resources. A write that names no channel advances every channel through the base values of each
    ///     resource.
    /// </summary>
    internal static async Task StageVersionsAsync(
        DbContext context,
        ScimCreateSession session,
        ScimProvisioningScope scope,
        IReadOnlyList<ScimChannelChange> changes,
        CancellationToken cancellationToken
    )
    {
        if (changes.Count == 0)
        {
            return;
        }

        var keys = changes
            .Select(change => change.Resource.StorageKey)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (scope.ChannelFields is not { } fields)
        {
            var stale = await context
                .Set<ScimChannelVersionRecord>()
                .AsTracking()
                .Where(row => keys.Contains(row.StorageKey))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (var row in stale)
            {
                session.Approve(context.Remove(row));
            }

            return;
        }

        var readers = changes
            .Select(change => (change.Resource,
                Channels: ScimChannelWriteRules.Readers(fields, change.Type, change.Changed)))
            .ToList();

        var channels = readers
            .SelectMany(item => item.Channels)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (channels.Length == 0)
        {
            return;
        }

        await context
            .Set<ScimChannelVersionRecord>()
            .AsTracking()
            .Where(row => keys.Contains(row.StorageKey) && channels.Contains(row.ChannelId))
            .LoadAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var (resource, readerChannels) in readers)
        {
            Advance(context, session, resource, readerChannels);
        }
    }

    private static void Advance(
        DbContext context,
        ScimCreateSession session,
        ScimResourceRecord resource,
        IReadOnlyList<string> channels
    )
    {
        var storeScope = new ScimProvisioningScope(resource.TenantId, resource.SourceId, "store");
        var token = ScimResourceVersion.Token(storeScope, resource.ResourceType, resource.Id, resource.Revision);
        var local = context.Set<ScimChannelVersionRecord>()
            .Local;

        foreach (var channel in channels)
        {
            var row = local.FirstOrDefault(item => item.StorageKey == resource.StorageKey && item.ChannelId == channel);
            if (row is null)
            {
                session.Approve(
                    context.Add(
                        new ScimChannelVersionRecord
                        {
                            StorageKey = resource.StorageKey,
                            ChannelId = channel,
                            Revision = resource.Revision,
                            ModifiedUtcTicks = resource.ModifiedUtcTicks,
                            VersionToken = token,
                        }));

                continue;
            }

            row.Revision = resource.Revision;
            row.ModifiedUtcTicks = resource.ModifiedUtcTicks;
            row.VersionToken = token;
            var entry = context.Entry(row);
            entry.DetectChanges();
            session.Approve(entry);
        }
    }

    /// <summary>Moves the base values of a resource to its current revision when a write names no channel.</summary>
    internal static void AdvanceBase(
        ScimProvisioningScope scope,
        EntityEntry<ScimResourceRecord> entry
    )
    {
        if (scope.ChannelFields is not null)
        {
            return;
        }

        entry.Property(row => row.ChannelBaseRevision)
            .CurrentValue = entry.Property(row => row.Revision)
            .CurrentValue;

        entry.Property(row => row.ChannelBaseModifiedUtcTicks)
            .CurrentValue = entry.Property(row => row.ModifiedUtcTicks)
            .CurrentValue;
    }

    /// <summary>Removes the origins and the channel versions of a deleted resource.</summary>
    internal static async Task StageDeleteAsync(
        DbContext context,
        ScimCreateSession session,
        string storageKey,
        CancellationToken cancellationToken
    )
    {
        await StageDeleteAsync<ScimFieldOriginRecord>(context, session, storageKey, cancellationToken)
            .ConfigureAwait(false);

        await StageDeleteAsync<ScimChannelVersionRecord>(context, session, storageKey, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Replaces the modification time and the version of a snapshot with the values of the channel of the
    ///     scope.
    /// </summary>
    internal static async Task<ScimResourceSnapshot> ViewAsync(
        DbContext context,
        ScimProvisioningScope scope,
        ScimResourceSnapshot snapshot,
        CancellationToken cancellationToken
    )
    {
        if (scope.ChannelId is not { } channel
            || !snapshot.Resource.TryGetProperty(ScimAttributeNames.Id, out var idElement)
            || idElement.GetString() is not { } id)
        {
            return snapshot;
        }

        var key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id);

        // WHY: A view must not start tracking rows that a later write of the same unit attaches itself.
        var version = context
                .Set<ScimChannelVersionRecord>()
                .Local
                .FirstOrDefault(row => row.StorageKey == key && row.ChannelId == channel)
            ?? await context
                .Set<ScimChannelVersionRecord>()
                .AsNoTracking()
                .SingleOrDefaultAsync(row => row.StorageKey == key && row.ChannelId == channel, cancellationToken)
                .ConfigureAwait(false);

        if (version is not null)
        {
            return With(snapshot, version.Revision, version.ModifiedUtcTicks);
        }

        var resource = context
                .Set<ScimResourceRecord>()
                .Local
                .FindEntry(key)
                ?.Entity
            ?? await context
                .Set<ScimResourceRecord>()
                .AsNoTracking()
                .SingleOrDefaultAsync(row => row.StorageKey == key, cancellationToken)
                .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The resource of a channel view is missing.");

        return With(snapshot, resource.ChannelBaseRevision, resource.ChannelBaseModifiedUtcTicks);
    }

    private static ScimResourceSnapshot With(
        ScimResourceSnapshot snapshot,
        long revision,
        long modifiedUtcTicks
    )
    {
        var document = JsonObject.Create(snapshot.Resource)
            ?? throw new InvalidOperationException("The resource snapshot is not an object.");

        if (document[ScimAttributeNames.Meta] is JsonObject meta)
        {
            meta[ScimAttributeNames.LastModified] = new DateTimeOffset(modifiedUtcTicks, TimeSpan.Zero);
            meta[ScimAttributeNames.Version] = "\"" + revision.ToString(CultureInfo.InvariantCulture) + "\"";
        }

        // WHY: The read checked the related identities of the snapshot instance; the view must keep that check, or
        // the projection would remove the related identities it already narrowed.
        return ScimGrantedSnapshot.WithView(snapshot, JsonSerializer.SerializeToElement(document), revision);
    }

    private static async Task StageDeleteAsync<T>(
        DbContext context,
        ScimCreateSession session,
        string storageKey,
        CancellationToken cancellationToken
    )
        where T : class
    {
        var rows = await context
            .Set<T>()
            .AsTracking()
            .Where(row => EF.Property<string>(row, nameof(ScimChannelVersionRecord.StorageKey)) == storageKey)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var row in rows)
        {
            session.Approve(context.Remove(row));
        }
    }
}
