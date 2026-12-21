using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string CreateReferenced = """
        {"method":"POST","path":"/Users","bulkId":"n","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],
        "userName":"referenced"}}
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_PatchOfTheUserCreatedByTheOtherOperation_CreatesFirstWithoutAskingTheHostLease(
        bool forward
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.LockAnyMethod = true;
        var writes = RecordWrites(host);
        var patch = DisplayNamePatchAt("/Users/bulkId:n", "updated");
        var created = forward
            ? 1
            : 0;

        // Act
        using var result = await host.PostAsync(
            forward
                ? patch + "," + CreateReferenced
                : CreateReferenced + "," + patch,
            cancellationToken);

        var rows = result.Operations;
        var order = writes.Events.ToArray();
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("201", Text(rows[created], "status"));
        Assert.Equal("n", Text(rows[created], "bulkId"));
        Assert.Equal("200", Text(rows[1 - created], "status"));
        Assert.Equal(Text(rows[created], "location"), Text(rows[1 - created], "location"));
        Assert.Equal(0, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.Equal(s_serialOrder, order.Take(4));
        Assert.Equal(1, writes.DistinctCallers);
        Assert.Equal(
            "updated",
            Assert.Single(stored.Values)
                .DisplayName);

        Assert.Equal(
            2,
            Assert.Single(stored.Values)
                .Revision);
    }

    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(true, 1, 2)]
    public async Task PostBulk_IndependentPatchBesideAPatchOfALaterCreate_AsksTheHostLeaseOnlyOnceTheCreateIsCommitted(
        bool dependentFirst,
        int lockRequests,
        int attempts
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithRoomAsync(3, cancellationToken);
        var id = await ArrangeSingleUserAsync(host, cancellationToken);
        var dependent = DisplayNamePatchAt("/Users/bulkId:n", "dependent");
        var independent = DisplayNamePatchAt("/Users/" + id, "independent");
        var independentIndex = dependentFirst
            ? 1
            : 0;

        // Act
        using var result = await host.PostAsync(
            (dependentFirst
                ? dependent + "," + independent
                : independent + "," + dependent)
            + ","
            + CreateReferenced,
            cancellationToken);

        var rows = result.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var createdId = ResourceId(rows[2]);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(["200", "200", "201"], Statuses(rows));
        Assert.Equal("https://bulk.example/scim/Users/" + id, Text(rows[independentIndex], "location"));
        Assert.Equal("https://bulk.example/scim/Users/" + createdId, Text(rows[1 - independentIndex], "location"));
        Assert.Equal(lockRequests, host.Isolation.LockRequests);
        Assert.Equal(attempts, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal("independent", stored[id].DisplayName);
        Assert.Equal("dependent", stored[createdId].DisplayName);
        Assert.All(stored.Values, row => Assert.Equal(2, row.Revision));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PostBulk_PatchOfAnUnknownCollectionBesideAnIndependentPatch_Returns404ForItWithoutAHostLease(
        int position
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var id = await ArrangeSingleUserAsync(host, cancellationToken);

        // Act
        using var result = await host.PostAsync(
            Ordered(id, DisplayNamePatchAt("/Unknown/1", "lost"), position),
            cancellationToken);

        var rows = result.Operations;
        var failure = rows[position]
            .GetProperty("response");

        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("404", Text(rows[position], "status"));
        Assert.Equal("404", Text(failure, "status"));
        Assert.False(failure.TryGetProperty("scimType", out _));
        Assert.Equal("The target resource endpoint is unavailable.", Text(failure, "detail"));
        Assert.Equal("200", Text(rows[1 - position], "status"));
        Assert.Equal(0, host.Isolation.LockRequests);
        Assert.Equal("updated", stored[id].DisplayName);
        Assert.Equal(2, stored[id].Revision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PostBulk_PatchWithAnUnknownOperationBesideAnIndependentPatch_Returns400ForItInRequestOrder(
        int position
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var part = PatchPart(ids[1], """{"op":"rename","path":"displayName","value":"lost"}""");

        // Act
        using var result = await host.PostAsync(Ordered(ids[0], part, position), cancellationToken);
        var rows = result.Operations;
        var failure = rows[position]
            .GetProperty("response");

        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("400", Text(rows[position], "status"));
        Assert.Equal("https://bulk.example/scim/Users/" + ids[1], Text(rows[position], "location"));
        Assert.Equal("400", Text(failure, "status"));
        Assert.Equal("invalidSyntax", Text(failure, "scimType"));
        Assert.Equal("The PATCH document has invalid operation syntax.", Text(failure, "detail"));
        Assert.Equal("200", Text(rows[1 - position], "status"));
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal("updated", stored[ids[0]].DisplayName);
        Assert.Equal(2, stored[ids[0]].Revision);
        Assert.Equal(1, stored[ids[1]].Revision);
        Assert.Equal(3, journal);
    }

    [Fact]
    public async Task PostBulk_IndependentPatchesWithAZeroErrorThreshold_RunsBothUnderTheHostLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), 0, cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(2, host.Isolation.Attempts);
        Assert.Equal(s_pairOrder, writes.Events.Take(4));
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
    }

    [Theory]
    [InlineData(true, "ManagerTargetKey = '-'", false)]
    [InlineData(true, "ManagerTargetKey = '-'", true)]
    [InlineData(false, "ScalarMatchKey = NULL", false)]
    [InlineData(false, "ScalarMatchKey = NULL", true)]
    public async Task PostBulk_UnrelatedRenameBesideAnEmployeeWithAnUnprovenManagerTarget_AppliesBothInRequestOrder(
        bool reference,
        string storedKey,
        bool employeeFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var (manager, other) = await ArrangeManagerAsync(host, true, cancellationToken);
        var employee = ResourceId(await ArrangeEmployeeAsync(host, reference, manager, cancellationToken));
        var changed = await host.ExecuteSqlAsync(
            "UPDATE Bulk_ScimAttributeValues SET "
            + storedKey
            + " WHERE AttributePath = '"
            + (reference
                ? "manager.$ref"
                : "manager.value")
            + "'",
            cancellationToken);

        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(
            RenameAndEmployeePatch(other, employee, null, !employeeFirst),
            cancellationToken);

        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(1, changed);
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        AssertDeclinedPairRanSerially(host, writes);
        Assert.Equal("After", stored[other].DisplayName);
        Assert.Equal("Employee", stored[employee].DisplayName);
        Assert.Equal("Before", stored[manager].DisplayName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_UnrelatedRenameBesideAnEmployeeWithAManagerValue_RunsBothUnderTheHostLease(
        bool employeeFirst
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var (manager, other) = await ArrangeManagerAsync(host, true, cancellationToken);
        var employee = ResourceId(await ArrangeEmployeeAsync(host, false, manager, cancellationToken));
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(
            RenameAndEmployeePatch(other, employee, null, !employeeFirst),
            cancellationToken);

        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(2, host.Isolation.Attempts);
        Assert.Equal(s_pairOrder, writes.Events.Take(4));
        Assert.Equal("After", stored[other].DisplayName);
        Assert.Equal("Employee", stored[employee].DisplayName);
        Assert.Equal("Before", stored[manager].DisplayName);
    }

    private static Task<BulkHost> StartWithRoomAsync(
        int operations,
        CancellationToken cancellationToken
    ) => BulkHost.StartAsync(
        builder => builder.Services.AddSingleton(
            new ScimBulkOptions
            {
                // WHY: The endpoint reads the last registration; the default host allows two operations only.
                MaxOperations = operations,
                MaxPayloadBytes = 4096,
            }),
        cancellationToken);
}
