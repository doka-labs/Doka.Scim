namespace Doka.Scim.Protocol.Search;

/// <summary>One waiting position of the search queue.</summary>
/// <param name="Id">The request that waits.</param>
/// <param name="Wait">The longest wait in ticks, fixed at queue entry; zero before the entry.</param>
/// <param name="ClientCharged">Whether the client budget is charged.</param>
/// <param name="AggregateCharged">Whether the installation budget is charged.</param>
/// <param name="ClientSegment">The window segment of the client charge, or -1 without windows.</param>
/// <param name="AggregateSegment">The window segment of the installation charge, or -1 without windows.</param>
/// <param name="CandidatesCharged">Whether the password candidate budgets are charged.</param>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record ScimSearchRateTicket(
    Guid Id,
    long Wait,
    bool ClientCharged = false,
    bool AggregateCharged = false,
    long ClientSegment = -1,
    long AggregateSegment = -1,
    bool CandidatesCharged = false
);
