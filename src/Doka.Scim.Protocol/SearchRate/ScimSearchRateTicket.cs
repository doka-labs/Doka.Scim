namespace Doka.Scim.Protocol.Search;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ScimSearchRateTicket(
    Guid Id,
    long Deadline,
    bool ClientCharged = false,
    bool AggregateCharged = false,
    long ClientSegment = -1,
    long AggregateSegment = -1,
    bool CandidatesCharged = false
);
