namespace Doka.EntityFrameworkCore.Scim;

/// <summary>CLR type identity for the host-generated EF model of ScimDeliveryMessage.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ScimDeliveryMessage : IScimDeliveryState, IScimStorageMetadata
{
    internal ScimDeliveryMessage(
        string id,
        string destination,
        string pipeline,
        string stream,
        string tenant,
        string source,
        string target,
        string resourceType,
        string resourceId,
        string mapping,
        long generation,
        long sequence,
        string operationId,
        bool deleted,
        string fields,
        long created,
        long due
    )
    {
        Id = id;
        Destination = destination;
        Pipeline = pipeline;
        Stream = stream;
        Tenant = tenant;
        Source = source;
        Target = target;
        ResourceType = resourceType;
        ResourceId = resourceId;
        Mapping = mapping;
        Generation = generation;
        Sequence = sequence;
        OperationId = operationId;
        Deleted = deleted;
        Fields = fields;
        Created = created;
        Due = due;
    }

    internal string Id { get; init; }
    internal string Destination { get; init; }
    internal string Pipeline { get; init; }
    internal string Stream { get; init; }
    internal string Tenant { get; init; }
    internal string Source { get; init; }
    internal string Target { get; init; }
    internal string? CollectionKey { get; init; }
    internal string ResourceType { get; init; }
    internal string ResourceId { get; init; }
    internal long? ResourceRevision { get; init; }
    internal long? PreviousRevision { get; init; }
    internal string? Change { get; init; }
    internal string? ChangedFields { get; init; }
    internal string Mapping { get; init; }
    internal long Generation { get; init; }
    internal long Sequence { get; init; }
    internal string? ManagementMarker { get; init; }
    internal bool AccountProjection { get; init; }
    internal string? ContributionBaseSource { get; init; }
    internal string OperationId { get; init; }
    internal bool Deleted { get; init; }
    internal string Fields { get; init; }

    internal string? Payload
    {
        get;
        set
        {
            field = value;
            PayloadState = value is null
                ? ScimDeliveryPayloadState.Removed
                : ScimDeliveryPayloadState.Stored;
        }
    }

    // WHY: The cleanup looks for messages with values and for messages without them, and an index over the payload
    // itself would hold the values. An enum instead of a bool makes each engine compare the column with a constant;
    // SQLite and MariaDB use the index only in part for a bare bool.
    internal ScimDeliveryPayloadState PayloadState { get; private set; }

    internal ScimDeliveryState State { get; set; }
    internal long Created { get; init; }
    internal ScimTargetImpact Impact { get; set; }
    internal string? RecoveryId { get; set; }
    internal long Due { get; set; }
    internal long? FirstAttempt { get; set; }
    internal int Attempts { get; set; }
    internal string? Claim { get; set; }
    internal long Version { get; set; }
    internal long? Finished { get; set; }
    internal bool Uncertain { get; set; }
    internal string? EvidenceId { get; set; }
    internal string? TraceParent { get; init; }
    internal string? OutcomeReason { get; set; }

    internal ScimTargetOperation Operation() => new(
        Id,
        Tenant,
        Source,
        Target,
        ResourceType,
        ResourceId,
        ResourceRevision,
        Mapping,
        Generation,
        Sequence,
        OperationId,
        Deleted,
        ContributionBaseSource,
        ManagementMarker is null
            ? null
            : JsonSerializer.Deserialize<ScimTargetResumeMarker>(ManagementMarker),
        AccountProjection)
    {
        Change = Change,
        PreviousRevision = PreviousRevision,
        ChangedFields = ChangedFields,
    };
}
