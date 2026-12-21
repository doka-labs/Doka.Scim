namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string Authorized = "authorized";

    private const string EnterpriseDepartment = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department";

    private static readonly string[] s_serialOrder = [Authorized, Committed, Authorized, Committed];
    private static readonly string[] s_pairOrder = [Authorized, Authorized, Committed, Committed];

    [Theory]
    [InlineData("add", 0)]
    [InlineData("add", 1)]
    [InlineData("pathless", 0)]
    [InlineData("pathless", 1)]
    public async Task PostBulk_DisplayNameAssignmentBesideAnIndependentPatch_RunsBothUnderTheHostLease(
        string shape,
        int position
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);
        var part = shape == "add"
            ? PatchPart(ids[1], """{"op":"add","path":"displayName","value":"assigned"}""")
            : PatchPart(ids[1], """{"op":"replace","value":{"displayName":"assigned"}}""");

        // Act
        using var result = await host.PostAsync(Ordered(ids[0], part, position), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(2, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal(3, writes.DistinctCallers);
        Assert.Equal(s_pairOrder, writes.Events.Take(4));
        Assert.Equal("updated", stored[ids[0]].DisplayName);
        Assert.Equal("assigned", stored[ids[1]].DisplayName);
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
    }

    [Theory]
    [InlineData("post", 0, "201", 3)]
    [InlineData("post", 1, "201", 3)]
    [InlineData("put", 0, "200", 2)]
    [InlineData("put", 1, "200", 2)]
    [InlineData("delete", 0, "204", 1)]
    [InlineData("delete", 1, "204", 1)]
    public async Task PostBulk_AnotherMethodBesideAnIndependentPatch_AppliesBothInRequestOrder(
        string method,
        int position,
        string expected,
        int remaining
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.LockAnyMethod = true;
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);
        var part = method switch
        {
            "post" => """
                {"method":"POST","path":"/Users","bulkId":"n",
                "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"added"}}
                """,
            "put" => """{"method":"PUT","path":"/Users/"""
                + ids[1]
                + "\",\"data\":"
                + """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:"""
                + """User"],"userName":"person1","displayName":"replaced"}}""",
            _ => """{"method":"DELETE","path":"/Users/""" + ids[1] + "\"}",
        };

        // Act
        using var result = await host.PostAsync(Ordered(ids[0], part, position), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("200", Text(result.Operations[1 - position], "status"));
        Assert.Equal(expected, Text(result.Operations[position], "status"));
        AssertDeclinedPairRanSerially(host, writes);
        Assert.Equal("updated", stored[ids[0]].DisplayName);
        Assert.Equal(2, stored[ids[0]].Revision);
        Assert.Equal(remaining, stored.Count);
        Assert.Equal(4, journal);
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"active","value":false}""", 0)]
    [InlineData("""{"op":"replace","path":"active","value":false}""", 1)]
    [InlineData("""{"op":"replace","path":"name.givenName","value":"Given"}""", 0)]
    [InlineData("""{"op":"replace","path":"name.givenName","value":"Given"}""", 1)]
    [InlineData("""{"op":"replace","path":"userName","value":"renamed"}""", 0)]
    [InlineData("""{"op":"replace","path":"userName","value":"renamed"}""", 1)]
    [InlineData("""{"op":"replace","path":"%department%","value":"Sales"}""", 0)]
    [InlineData("""{"op":"replace","path":"%department%","value":"Sales"}""", 1)]
    [InlineData("""{"op":"replace","value":{"displayName":"both","active":false}}""", 0)]
    [InlineData("""{"op":"replace","value":{"displayName":"both","active":false}}""", 1)]
    [InlineData(
        """{"op":"replace","path":"displayName","value":"one"},{"op":"replace","path":"displayName","value":"two"}""",
        0)]
    [InlineData(
        """{"op":"replace","path":"displayName","value":"one"},{"op":"replace","path":"displayName","value":"two"}""",
        1)]
    public async Task PostBulk_AnotherPatchShapeBesideAnIndependentPatch_AppliesBothInRequestOrder(
        string operations,
        int position
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);
        var part = PatchPart(
            ids[1],
            operations.Replace("%department%", EnterpriseDepartment, StringComparison.Ordinal));

        // Act
        using var result = await host.PostAsync(Ordered(ids[0], part, position), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        AssertDeclinedPairRanSerially(host, writes);
        Assert.Equal("updated", stored[ids[0]].DisplayName);
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PostBulk_DisplayNameRemovalBesideAnIndependentPatch_AppliesBothInRequestOrder(
        int position
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        using var named = await host.ArrangeStatusesAsync(
            DisplayNamePatch(ids[1], "Before", null),
            s_updatedOnce,
            cancellationToken);

        var writes = RecordWrites(host);
        var part = PatchPart(ids[1], """{"op":"remove","path":"displayName"}""");

        // Act
        using var result = await host.PostAsync(Ordered(ids[0], part, position), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        AssertDeclinedPairRanSerially(host, writes);
        Assert.Equal("updated", stored[ids[0]].DisplayName);
        Assert.Null(stored[ids[1]].DisplayName);
        Assert.Equal(3, stored[ids[1]].Revision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PostBulk_PutCarryingAPatchDocumentBesideAnIndependentPatch_Returns400ForItInRequestOrder(
        int position
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.LockAnyMethod = true;
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var part = DisplayNamePatch(ids[1], "replaced", null)
            .Replace("\"PATCH\"", "\"PUT\"", StringComparison.Ordinal);

        // Act
        using var result = await host.PostAsync(Ordered(ids[0], part, position), cancellationToken);
        var rows = result.Operations;
        var failure = rows[position]
            .GetProperty("response");

        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("400", Text(rows[position], "status"));
        Assert.Equal("400", Text(failure, "status"));
        Assert.Equal("invalidValue", Text(failure, "scimType"));
        Assert.Equal("The resource does not satisfy its schema.", Text(failure, "detail"));
        Assert.Equal("200", Text(rows[1 - position], "status"));
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal("updated", stored[ids[0]].DisplayName);
        Assert.Null(stored[ids[1]].DisplayName);
        Assert.Equal(1, stored[ids[1]].Revision);
    }

    private static string Ordered(
        string independentId,
        string part,
        int position
    )
    {
        var independent = DisplayNamePatch(independentId, "updated", null);

        return position == 0
            ? part + "," + independent
            : independent + "," + part;
    }

    private static string PatchPart(
        string id,
        string operations
    ) => "{\"method\":\"PATCH\",\"path\":\"/Users/"
        + id
        + "\",\"data\":{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:PatchOp\"],\"Operations\":["
        + operations
        + "]}}";

    private static WriteRecord RecordWrites(
        BulkHost host
    )
    {
        var record = new WriteRecord();
        host.AfterCommit = new AfterBulkCommit(_ => record.Events.Enqueue(Committed));
        host.Isolation.OnWriteAuthorization = (caller, _, _) =>
        {
            record.Callers.Enqueue(caller);
            record.Events.Enqueue(Authorized);
        };

        return record;
    }

    private static void AssertDeclinedPairRanSerially(
        BulkHost host,
        WriteRecord writes
    )
    {
        var order = writes.Events.ToArray();
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal(1, writes.DistinctCallers);
        Assert.Equal(2, order.Count(entry => entry == Committed));
        Assert.Equal(s_serialOrder, order.Take(4));
    }

    // WHY: Serial dispatch authorizes every operation as the principal of the request and authorizes the second
    // operation only after the first commit. A pair authorizes each operation under its own copy of the caller and
    // has both authorizations in flight before either commit. Releasing the response authorizes again afterwards,
    // so only the first four events tell the two apart.
    private sealed class WriteRecord
    {
        internal ConcurrentQueue<string> Events { get; } = new();
        internal ConcurrentQueue<ClaimsPrincipal> Callers { get; } = new();

        internal int DistinctCallers => Callers
            .Distinct(ReferenceEqualityComparer.Instance)
            .Count();
    }
}
