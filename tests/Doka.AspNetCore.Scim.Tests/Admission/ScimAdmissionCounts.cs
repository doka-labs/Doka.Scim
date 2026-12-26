using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

/// <summary>Reduces a snapshot to its counts, for tests that say nothing about scope, queue policy or waits.</summary>
internal static class ScimAdmissionCounts
{
    internal static ScimAdmissionSnapshot Of(
        ScimAdmissionSnapshot? snapshot
    )
    {
        Assert.NotNull(snapshot);

        return new ScimAdmissionSnapshot(
            snapshot.Capacity,
            snapshot.Requests,
            snapshot.Workers,
            snapshot.SerialReservations,
            snapshot.Waiting);
    }
}
