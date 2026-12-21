namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string OtherTenant = "second-tenant";
    private const string OtherSource = "second-source";

    [Theory]
    [InlineData(OtherTenant, "two/source", 0)]
    [InlineData(OtherTenant, "two/source", 1)]
    [InlineData(OtherSource, "one/second", 0)]
    [InlineData(OtherSource, "one/second", 1)]
    public async Task PostBulk_PatchOfAnotherInventorysUserBesideAnOwnPatch_RunsThePairAndReturns404ForTheForeignUser(
        string caller,
        string inventory,
        int foreignPosition
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.Inventory = InventoryOf;
        var foreign = await ArrangeSingleUserAsync(host, cancellationToken);
        var own = await ArrangeUserAsAsync(host, caller, "own", cancellationToken);
        var writes = RecordWrites(host);
        var foreignPatch = DisplayNamePatch(foreign, "taken", null);
        var ownPatch = DisplayNamePatch(own, "updated", null);

        // Act
        using var result = await host.PostAsAsync(
            caller,
            foreignPosition == 0
                ? foreignPatch + "," + ownPatch
                : ownPatch + "," + foreignPatch,
            cancellationToken);

        var rows = result.Operations;
        var failure = rows[foreignPosition]
            .GetProperty("response");

        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("404", Text(rows[foreignPosition], "status"));
        Assert.Equal("404", Text(failure, "status"));
        Assert.False(failure.TryGetProperty("scimType", out _));
        Assert.Equal("Resource not found.", Text(failure, "detail"));
        Assert.Equal("200", Text(rows[1 - foreignPosition], "status"));
        Assert.Equal([inventory], host.Isolation.LockedInventories);
        Assert.Equal(2, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal(s_pairOrder.Take(3), writes.Events.Take(3));
        Assert.Null(stored[foreign].DisplayName);
        Assert.Equal(1, stored[foreign].Revision);
        Assert.Equal("updated", stored[own].DisplayName);
        Assert.Equal(2, stored[own].Revision);
        Assert.Equal(3, journal);
    }

    [Fact]
    public async Task PostBulk_TwoInventoriesRenameTheirOwnUsers_LeasesEachPairForItsOwnInventory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.Inventory = InventoryOf;
        string[] first = [.. await ArrangeTwoUsersAsync(host, cancellationToken)];
        string[] second =
        [
            await ArrangeUserAsAsync(host, OtherTenant, "person0", cancellationToken),
            await ArrangeUserAsAsync(host, OtherTenant, "person1", cancellationToken),
        ];

        // Act
        using var one = await host.PostAsync(DisplayNamePatches(first, -1), cancellationToken);
        using var two = await host.PostAsAsync(
            OtherTenant,
            DisplayNamePatch(second[0], "beta", null) + "," + DisplayNamePatch(second[1], "beta", null),
            cancellationToken);

        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(s_updatedTwice, Statuses(one.Operations));
        Assert.Equal(s_updatedTwice, Statuses(two.Operations));
        Assert.Equal(["one/source", "two/source"], host.Isolation.LockedInventories);
        Assert.Equal(4, host.Isolation.Attempts);
        Assert.All(first, id => Assert.Equal(("one", "updated"), (stored[id].TenantId, stored[id].DisplayName)));
        Assert.All(second, id => Assert.Equal(("two", "beta"), (stored[id].TenantId, stored[id].DisplayName)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PostBulk_PatchOfTheBoundSubjectBesideAnIndependentPatch_RunsBothUnderTheHostLease(
        int aliasPosition
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subject = new BoundSubject();
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IScimMeResolver>(subject),
            cancellationToken);

        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        subject.Id = ids[1];
        var writes = RecordWrites(host);
        var alias = DisplayNamePatchAt("/Me", "self");

        // Act
        using var result = await host.PostAsync(Ordered(ids[0], alias, aliasPosition), cancellationToken);
        var rows = result.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(rows));
        Assert.Equal("https://bulk.example/scim/Users/" + ids[1], Text(rows[aliasPosition], "location"));
        Assert.Equal("https://bulk.example/scim/Users/" + ids[0], Text(rows[1 - aliasPosition], "location"));
        Assert.Equal(1, host.Isolation.LockRequests);

        // WHY: The alias is authorized a second time before its commit, still under the host lease.
        Assert.Equal(3, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal(s_pairOrder.Take(2), writes.Events.Take(2));
        Assert.Equal("updated", stored[ids[0]].DisplayName);
        Assert.Equal("self", stored[ids[1]].DisplayName);
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
    }

    [Theory]
    [InlineData(0, "updated")]
    [InlineData(1, "self")]
    public async Task PostBulk_PatchOfTheBoundSubjectBesideAPatchOfTheSameUser_AppliesBothInRequestOrder(
        int aliasPosition,
        string lastName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subject = new BoundSubject();
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IScimMeResolver>(subject),
            cancellationToken);

        var id = await ArrangeSingleUserAsync(host, cancellationToken);
        subject.Id = id;
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(
            Ordered(id, DisplayNamePatchAt("/Me", "self"), aliasPosition),
            cancellationToken);

        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal(1, writes.DistinctCallers);
        Assert.Equal(2, writes.Events.Count(entry => entry == Committed));

        Assert.Equal(lastName, stored[id].DisplayName);
        Assert.Equal(3, stored[id].Revision);
    }

    [Fact]
    public async Task PostBulk_IndependentPatchBeforeAGroupThatContainsItself_AppliesBothWithoutAskingTheHostLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;
        host.Isolation.LockAnyMethod = true;
        var id = await ArrangeSingleUserAsync(host, cancellationToken);

        // Act
        using var result = await host.PostAsync(
            DisplayNamePatch(id, "updated", null)
            + ","
            + SelfMemberCreate()
                .ToJsonString(),
            cancellationToken);

        var rows = result.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(["200", "201"], Statuses(rows));
        Assert.Equal("self", Text(rows[1], "bulkId"));
        Assert.Equal(0, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.Equal("updated", stored[id].DisplayName);
        Assert.Equal("Circular", stored[ResourceId(rows[1])].DisplayName);
    }

    private static (string Tenant, string Source) InventoryOf(
        ClaimsPrincipal caller
    ) => caller.Identity?.Name switch
    {
        OtherTenant => ("two", "source"),
        OtherSource => ("one", "second"),
        _ => ("one", "source"),
    };

    private static async Task<string> ArrangeUserAsAsync(
        BulkHost host,
        string caller,
        string name,
        CancellationToken cancellationToken
    )
    {
        using var created = await host.PostAsAsync(
            caller,
            "{\"method\":\"POST\",\"path\":\"/Users\",\"bulkId\":\"u\",\"data\":"
            + "{\"schemas\":[\"urn:ietf:params:scim:schemas:core:2.0:User\"],\"userName\":\""
            + name
            + "\"}}",
            cancellationToken);

        return Text(created.Operations[0], "status") == "201"
            ? ResourceId(created.Operations[0])
            : throw new InvalidOperationException("The arranged user was not created.");
    }

    private sealed class BoundSubject : IScimMeResolver
    {
        internal string? Id { get; set; }

        public ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimMeBinding?>(
            new ScimMeBinding("one", "source", ScimIdentityResourceTypes.User, Id));
    }
}
