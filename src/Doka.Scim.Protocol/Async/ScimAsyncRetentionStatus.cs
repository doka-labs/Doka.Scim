namespace Doka.Scim.Protocol.Async;

/// <summary>Counts stored operation data whose lifetime ended and that the next worker passes remove.</summary>
/// <remarks>
///     The counts cover every tenant and source of the store and carry no request data. A count that does not return to
///     zero after several passes shows that the cleanup fails or falls behind. Removed data is not counted.
/// </remarks>
/// <param name="Inputs">Operations whose sensitive input is past its deadline.</param>
/// <param name="OldestInputDue">When the oldest of them became due.</param>
/// <param name="Results">Completed operations whose result is past the result lifetime.</param>
/// <param name="OldestResultDue">When the oldest of them became due.</param>
/// <param name="Evidence">Completed operations whose evidence is past the history lifetime.</param>
/// <param name="OldestEvidenceDue">When the oldest of them became due.</param>
[PublicAPI]
public sealed record ScimAsyncRetentionStatus(
    int Inputs,
    DateTimeOffset? OldestInputDue,
    int Results,
    DateTimeOffset? OldestResultDue,
    int Evidence,
    DateTimeOffset? OldestEvidenceDue
);
