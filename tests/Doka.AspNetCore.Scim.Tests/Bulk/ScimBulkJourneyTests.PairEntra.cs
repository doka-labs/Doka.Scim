namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string EntraConnection = "entra";

    // WHY: The one place that states how a rejected group name is reported under the compatibility binding.
    private const string EntraGroupConflictDetail = "Group display name conflict.";

    [Fact]
    public async Task PostBulk_IndependentPatchesUnderAnActiveEntraBinding_RunsBothUnderTheHostLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithEntraAsync(true, cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        var writes = RecordWrites(host);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(s_updatedTwice, Statuses(result.Operations));
        Assert.Equal(1, host.Isolation.LockRequests);
        Assert.Equal(2, host.Isolation.Attempts);
        Assert.False(host.Isolation.Held);
        Assert.Equal(s_pairOrder, writes.Events.Take(4));
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.Equal(4, journal);
    }

    [Fact]
    public async Task PostBulk_TwoGroupsWithEquivalentNamesWithoutTheEntraBinding_CreatesBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithEntraAsync(false, cancellationToken);

        // Act
        using var result = await host.PostAsync(
            GroupCreate("a", "Team") + "," + GroupCreate("b", "TEAM"),
            cancellationToken);

        var rows = result.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("201", Text(rows[0], "status"));
        Assert.Equal("201", Text(rows[1], "status"));
        Assert.Equal("b", Text(rows[1], "bulkId"));
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.Equal(2, stored.Count);
    }

    [Fact]
    public async Task PostBulk_TwoGroupsWithEquivalentNamesUnderTheEntraBinding_RefusesTheSecond()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithEntraAsync(true, cancellationToken);

        // Act
        using var result = await host.PostAsync(
            GroupCreate("a", "Team") + "," + GroupCreate("b", "TEAM"),
            cancellationToken);

        var rows = result.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("201", Text(rows[0], "status"));
        Assert.Equal("409", Text(rows[1], "status"));
        Assert.Equal("b", Text(rows[1], "bulkId"));
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.Single(stored);
    }

    [Fact]
    public async Task PostBulk_TwoGroupsWithEquivalentNamesUnderAnActiveBinding_ReportsTheConflictWithoutALocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithEntraAsync(true, cancellationToken);

        // Act
        using var result = await host.PostAsync(
            GroupCreate("a", "Team") + "," + GroupCreate("b", "TEAM"),
            cancellationToken);

        // Assert
        var second = result.Operations[1];
        AssertEntraGroupConflict(second);
        Assert.False(second.TryGetProperty("location", out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PostBulk_GroupRenameToATakenNameBesideAUserPatchUnderAnActiveEntraBinding_Returns409ForTheGroup(
        int groupPosition
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithEntraAsync(true, cancellationToken);
        var user = await ArrangeSingleUserAsync(host, cancellationToken);
        using var created = await host.ArrangeStatusesAsync(
            GroupCreate("a", "Team") + "," + GroupCreate("b", "Other"),
            s_createdTwice,
            cancellationToken);

        var other = ResourceId(
            created
                .RootElement
                .GetProperty("Operations")[1]);

        var writes = RecordWrites(host);
        var askedBefore = host.Isolation.LockRequests;
        var rename = DisplayNamePatchAt("/Groups/" + other, "TEAM");
        var patch = DisplayNamePatch(user, "updated", null);

        // Act
        using var result = await host.PostAsync(
            groupPosition == 0
                ? rename + "," + patch
                : patch + "," + rename,
            cancellationToken);

        var rows = result.Operations;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("409", Text(rows[groupPosition], "status"));
        AssertEntraGroupConflict(rows[groupPosition]);
        Assert.Equal("https://bulk.example/scim/Groups/" + other, Text(rows[groupPosition], "location"));
        Assert.Equal("200", Text(rows[1 - groupPosition], "status"));
        Assert.Equal(askedBefore + 1, host.Isolation.LockRequests);
        Assert.Equal(0, host.Isolation.Attempts);
        Assert.Equal(1, writes.DistinctCallers);
        Assert.Equal("Other", stored[other].DisplayName);
        Assert.Equal(1, stored[other].Revision);
        Assert.Equal("updated", stored[user].DisplayName);
        Assert.Equal(2, stored[user].Revision);
        Assert.Equal(4, journal);
    }

    private static void AssertEntraGroupConflict(
        JsonElement row
    )
    {
        var failure = row.GetProperty("response");
        Assert.Equal("409", Text(failure, "status"));
        Assert.Equal("uniqueness", Text(failure, "scimType"));
        Assert.Equal(EntraGroupConflictDetail, Text(failure, "detail"));
    }

    private static string GroupCreate(
        string bulkId,
        string name
    ) => "{\"method\":\"POST\",\"path\":\"/Groups\",\"bulkId\":\""
        + bulkId
        + "\",\"data\":{\"schemas\":[\"urn:ietf:params:scim:schemas:core:2.0:Group\"],\"displayName\":\""
        + name
        + "\"}}";

    private static async Task<BulkHost> StartWithEntraAsync(
        bool active,
        CancellationToken cancellationToken
    )
    {
        var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IScimEntraProfileAuthority, EntraGrants>(),
            cancellationToken);

        try
        {
            host.Isolation.AllowGroup = true;
            if (active)
            {
                var change = await host.UseScopeAsync(services => services
                    .GetRequiredService<EfScimEntraProfiles<HostContext>>()
                    .ChangeAsync(
                        new ScimProvisioningScope("one", "source", "administrator"),
                        EntraConnection,
                        0,
                        true,
                        cancellationToken));

                if (!change.Accepted)
                {
                    throw new InvalidOperationException("The compatibility binding was not activated.");
                }

                host.Isolation.BoundConnection = EntraConnection;
            }

            return host;
        }
        catch
        {
            await host.DisposeAsync();
            throw;
        }
    }

    private sealed class EntraGrants : IScimEntraProfileAuthority
    {
        public bool CanManage(
            ScimProvisioningScope administrator,
            string connectionId
        ) => administrator.ActorId == "administrator";

        public bool CanInspect(
            ScimProvisioningScope administrator,
            ScimEntraConflict rule,
            string resourceId
        ) => administrator.ActorId == "administrator";

        public string DescribeWriteConflict(
            ScimEntraConflict rule
        ) => rule == ScimEntraConflict.GroupDisplayName
            ? EntraGroupConflictDetail
            : "Email type conflict.";
    }
}
