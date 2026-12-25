namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Durable metadata linking this operation to one staged target or mapping.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimJournalMappingLink(
    string Kind,
    string EvidenceId,
    string Target,
    string? Mapping,
    long Generation
)
{
    /// <summary>Approved service identity when the evidence concerns a device backend.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Service { get; init; }

    /// <summary>Host-assigned identifier of the owned contribution incarnation.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? BindingId { get; init; }

    /// <summary>Binding revision frozen at the original decision.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? BindingRevision { get; init; }

    /// <summary>
    ///     The rule behind the desired status of the account when the evidence is an account event. It tells an
    ///     initial or retained status from a value that the source supplied.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(JsonStringEnumConverter<ScimAccountStatusOrigin>))]
    public ScimAccountStatusOrigin? StatusOrigin { get; init; }
}
