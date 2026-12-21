namespace Doka.EntityFrameworkCore.Scim;

internal sealed record ScimDeliveryRoute(
    string Tenant,
    string Source,
    string Target,
    string Mapping,
    long Generation,
    string Kind,
    bool AccountProjection = false
)
{
    internal string? CollectionKey { get; init; }

    internal string? DeviceService { get; init; }

    /// <summary>Gets the coordination row every writing unit of this target inventory locks first.</summary>
    internal string TargetLock => ScimIdentityReservation.KeyFor("delivery", "target", Destination);

    internal string Destination
    {
        get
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
    }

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
        var destination = Destination;
        var streamId = ScimDeliveryProfile.StreamKey(destination, Mapping, type, id);
        if (contributionBaseSource is not null)
        {
            streamId = ScimIdentityReservation.KeyFor(streamId, "private-contribution", contributionBaseSource);
        }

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
            pipeline: ScimIdentityReservation.KeyFor(destination, Mapping, type),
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
            ContributionBaseSource = contributionBaseSource,
            AccountProjection = AccountProjection,
            ManagementMarker = management is null
                ? null
                : JsonSerializer.Serialize(management),
            Payload = payload.GetRawText(),
            Impact = impact,
        };

        session.Approve(context.Add(message));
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
