using Doka.Scim.Protocol.Admission;
using Doka.Scim.Protocol.Bulk;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string ThresholdDetail = "The Bulk error threshold was reached before this operation.";
    private const string Committed = "committed";

    [Fact]
    public async Task PostBulk_IndependentPatchesUnderForcedSerialDispatch_UpdatesBothUsersWithoutAskingTheHostLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton(
                new ScimBulkOptions
                {
                    MaxOperations = 2,
                    MaxPayloadBytes = 1024,
                    ForceSerial = true,
                }),
            cancellationToken);

        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var dispatch = RecordDispatch(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var order = dispatch.Events.ToArray();
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(0, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.Equal(2, order.Count(entry => entry == Committed));
        Assert.True(Array.IndexOf(order, Committed) < Array.IndexOf(order, ids[1]));
        Assert.Equal(1, dispatch.DistinctCallers);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    [Fact]
    public async Task PostBulk_IndependentPatchesWithoutARegisteredHostIsolation_UpdatesBothUsersSerially()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.RemoveAll<IScimBulkHostIsolation>(),
            cancellationToken);

        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var dispatch = RecordDispatch(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var order = dispatch.Events.ToArray();
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(0, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.Equal(2, order.Count(entry => entry == Committed));
        Assert.True(Array.IndexOf(order, Committed) < Array.IndexOf(order, ids[1]));
        Assert.Equal(1, dispatch.DistinctCallers);
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    [Fact]
    public async Task PostBulk_IndependentPatchesUnderARegisteredHostIsolation_AsksTheHostLeaseOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var dispatch = RecordDispatch(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var order = dispatch.Events.ToArray();

        // Assert
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(2, host.Isolation.Attempts);
        Assert.Equal(2, order.Count(entry => entry == Committed));
        Assert.True(Array.IndexOf(order, ids[1]) < Array.IndexOf(order, Committed));
        Assert.Equal(3, dispatch.DistinctCallers);
    }

    [Fact]
    public async Task PostBulk_FirstPatchFailsAtTheThresholdUnderHostIsolation_DoesNotCommitTheIndependentPatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var dispatch = RecordDispatch(host);

        // Act
        using var result = await host.PostAsync(
            DisplayNamePatch(ids[0], "rejected", "\"unknown\"") + "," + DisplayNamePatch(ids[1], "updated", null),
            1,
            cancellationToken);

        var order = dispatch.Events.ToArray();
        var rows = result.Operations;
        var skipped = rows[1]
            .GetProperty("response");

        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("412", Text(rows[0], "status"));
        Assert.Equal("424", Text(rows[1], "status"));
        Assert.Equal("https://bulk.example/scim/Users/" + ids[1], Text(rows[1], "location"));
        Assert.Equal("424", Text(skipped, "status"));
        Assert.False(skipped.TryGetProperty("scimType", out _));
        Assert.Equal(ThresholdDetail, Text(skipped, "detail"));
        Assert.Equal(0, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.Contains(ids[0], order);
        Assert.DoesNotContain(ids[1], order);
        Assert.DoesNotContain(Committed, order);
        Assert.All(ids, id => Assert.Null(stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(1, stored[id].Revision));
        Assert.Equal(2, journal);
    }

    [Fact]
    public async Task PostBulk_FirstPatchFailsBelowTheThresholdUnderHostIsolation_CommitsTheIndependentPatchSerially()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);

        // Act
        using var result = await host.PostAsync(
            DisplayNamePatch(ids[0], "rejected", "\"unknown\"") + "," + DisplayNamePatch(ids[1], "updated", null),
            2,
            cancellationToken);

        var rows = result.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("412", Text(rows[0], "status"));
        Assert.Equal("200", Text(rows[1], "status"));
        Assert.Equal(0, host.Isolation.LockRequests);
        Assert.Null(stored[ids[0]].DisplayName);
        Assert.Equal("updated", stored[ids[1]].DisplayName);
        Assert.Equal(2, stored[ids[1]].Revision);
        Assert.Equal(3, journal);
    }

    private static DispatchRecord RecordDispatch(
        BulkHost host
    )
    {
        var record = new DispatchRecord();
        host.AfterCommit = new AfterBulkCommit(_ => record.Events.Enqueue(Committed));
        host.Isolation.OnPatchAuthorization = (caller, id) =>
        {
            record.Callers.Enqueue(caller);
            record.Events.Enqueue(id ?? "");
        };

        return record;
    }

    // WHY: A pair authorizes each operation under its own copy of the caller, and a leased pair has both
    // authorizations in flight before either commit. Serial dispatch authorizes every operation as the principal of
    // the request and starts the second one after the first commit. Both traits tell the two apart without timing.
    private sealed class DispatchRecord
    {
        internal ConcurrentQueue<string> Events { get; } = new();
        internal ConcurrentQueue<ClaimsPrincipal> Callers { get; } = new();

        internal int DistinctCallers => Callers
            .Distinct(ReferenceEqualityComparer.Instance)
            .Count();
    }
}
