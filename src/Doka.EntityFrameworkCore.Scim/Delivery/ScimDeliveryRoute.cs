namespace Doka.EntityFrameworkCore.Scim;

internal sealed record ScimDeliveryRoute(
    string Tenant,
    string Source,
    string Target,
    string Mapping,
    long Generation,
    string Kind,
    bool AccountProjection = false,
    string? DeviceService = null
)
{
    internal string? CollectionKey { get; init; }

    /// <summary>Computes the coordination row every writing unit of this target inventory locks first.</summary>
    internal string TargetLockKey() => ScimIdentityReservation.KeyFor("delivery", "target", DestinationKey());

    /// <summary>Computes the key of the target inventory that this route delivers to.</summary>
    internal string DestinationKey()
    {
        var key = ScimDeliveryProfile.DestinationKey(Tenant, Source, Target);
        if (DeviceService is { } service)
        {
            return ScimIdentityReservation.KeyFor(key, "device-withdrawal", service);
        }

        return AccountProjection
            ? ScimIdentityReservation.KeyFor(key, "account-projection", "destination")
            : key;
    }

    /// <summary>
    ///     Computes the key of the deliveries of one collection under one mapping to the target inventory.
    /// </summary>
    internal string PipelineKey() => ScimIdentityReservation.KeyFor(DestinationKey(), Mapping, Kind);

    internal static string CollectionKeyFor(
        string name,
        string endpoint,
        string schemaId
    ) => ScimIdentityReservation.KeyFor(name, endpoint, schemaId);

    internal static ScimDeliveryRoute From(
        ScimDeliveryProfile profile
    )
    {
        ArgumentNullException.ThrowIfNull(profile);

        return new ScimDeliveryRoute(
            profile.Tenant,
            profile.Source,
            profile.Target,
            profile.Mapping,
            profile.Generation,
            profile.Type.Name)
        {
            CollectionKey = CollectionKeyFor(profile.Type.Name, profile.Type.Endpoint, profile.Type.BaseSchema.Id),
        };
    }

    internal async Task<ScimDeliveryMessage> StageAsync(
        DbContext context,
        string id,
        long? revision,
        string operationId,
        bool deleted,
        ScimDeliveryCause cause,
        string? contributionBaseSource,
        JsonElement payload,
        long now,
        ScimTargetImpact impact,
        IEnumerable<ScimTargetDependency> membership,
        Func<ScimTargetOperation, JsonElement, IEnumerable<ScimTargetDependency>>? dependencies,
        ScimTargetResumeMarker? management,
        CancellationToken cancellationToken
    )
    {
        var type = Kind;
        var session = context.GetService<ScimCreateSession>();
        var destination = DestinationKey();
        var streamId = StreamKey(id, contributionBaseSource);

        var streams = context.Set<ScimDeliveryStreamRecord>();
        var stream = streams.Local.FindEntry(streamId)
                ?.Entity
            ?? await streams
                .AsTracking()
                .SingleOrDefaultAsync(row => row.Id == streamId, cancellationToken)
                .ConfigureAwait(false);

        if (stream is null)
        {
            stream = new ScimDeliveryStreamRecord(id: streamId);
            context.Add(stream);
        }

        stream.LastSequence = checked(stream.LastSequence + 1);
        session.Approve(context.Entry(stream));
        var message = new ScimDeliveryMessage(
            id: Guid
                .NewGuid()
                .ToString("N"),
            destination: destination,
            pipeline: PipelineKey(),
            stream: streamId,
            tenant: Tenant,
            source: Source,
            target: Target,
            resourceType: type,
            resourceId: id,
            mapping: Mapping,
            generation: Generation,
            sequence: stream.LastSequence,
            operationId: operationId,
            deleted: deleted,
            fields: JsonSerializer.Serialize(
                payload
                    .EnumerateObject()
                    .Select(field => field.Name)),
            due: now,
            created: now)
        {
            CollectionKey = CollectionKey,
            TraceParent = ScimTelemetry.CurrentTraceParent(),
            ResourceRevision = revision,
            Change = cause.Change,
            PreviousRevision = cause.PreviousRevision,
            ChangedFields = cause.ChangedFields,
            ContributionBaseSource = contributionBaseSource,
            AccountProjection = AccountProjection,
            ManagementMarker = management is null
                ? null
                : JsonSerializer.Serialize(management),
            Payload = payload.GetRawText(),
            Impact = impact,
        };

        session.Approve(context.Add(message));
        ScimDeliveryTransitionRecord.Stage(context, session, message, now);
        StageDependencies(
            context,
            session,
            destination,
            streamId,
            message,
            payload,
            membership,
            dependencies);

        return message;
    }

    /// <summary>Gets the key of the ordered deliveries of one object or of one private contribution to it.</summary>
    internal string StreamKey(
        string id,
        string? contributionBaseSource
    )
    {
        var key = ScimDeliveryProfile.StreamKey(DestinationKey(), Mapping, Kind, id);

        return contributionBaseSource is null
            ? key
            : ScimIdentityReservation.KeyFor(key, "private-contribution", contributionBaseSource);
    }

    private static void StageDependencies(
        DbContext context,
        ScimCreateSession session,
        string destination,
        string streamId,
        ScimDeliveryMessage message,
        JsonElement payload,
        IEnumerable<ScimTargetDependency> membership,
        Func<ScimTargetOperation, JsonElement, IEnumerable<ScimTargetDependency>>? dependencies
    )
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dependency in membership
            .Concat(dependencies?.Invoke(message.Operation(), payload) ?? [])
            .Distinct())
        {
            var prerequisite = ScimDeliveryProfile.StreamKey(
                destination,
                dependency.Mapping,
                dependency.ResourceType,
                dependency.ResourceId);

            if (prerequisite == streamId
                || dependency.MinimumRevision < 1
                || !seen.Add(prerequisite))
            {
                throw new InvalidOperationException("Invalid target delivery prerequisite.");
            }

            session.Approve(
                context.Add(
                    new ScimDeliveryDependency(
                        id: Guid
                            .NewGuid()
                            .ToString("N"),
                        message: message.Id,
                        requires: prerequisite,
                        minimumRevision: dependency.MinimumRevision,
                        requireLive: dependency.RequireLive)));
        }
    }
}
