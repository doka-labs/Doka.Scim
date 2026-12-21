namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string RejectEdgeSql = """
        CREATE TRIGGER RejectEdge BEFORE INSERT ON Bulk_ScimGroupMembers
        BEGIN SELECT RAISE(ABORT, 'private-edge-detail'); END;
        """;

    [Fact]
    public async Task PostBulk_ReciprocalGroupCreates_CreatesBothGroupsAsOneComponent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;

        // Act
        using var result = await host.PostAsync(ReciprocalGroups("Group"), cancellationToken);
        var entries = result.Operations;
        var members = await host.CountAsync<ScimGroupMemberRecord>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal("201", Text(entries[0], "status"));
        Assert.Equal("201", Text(entries[1], "status"));
        Assert.DoesNotContain("private-edge-detail", entries.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(2, members);
        Assert.Equal(2, journal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PostBulk_ReciprocalGroupCreates_ReportsEachGroupWithMatchingVersionAndLocation(
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;

        // Act
        using var result = await host.PostAsync(ReciprocalGroups("Group"), cancellationToken);
        var entry = result.Operations[index];
        var location = new Uri(Assert.IsType<string>(Text(entry, "location"), exactMatch: false), UriKind.Absolute);
        var expectedBody = entry.GetProperty("response");
        var meta = expectedBody.GetProperty("meta");

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(Text(entry, "version"), Text(meta, "version"));
        Assert.Equal(location.AbsoluteUri, Text(meta, "location"));
        Assert.False(expectedBody.TryGetProperty("displayName", out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task GetGroup_AfterReciprocalBulkCreates_ReturnsTheBulkRepresentationAndVersion(
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;
        using var result = await host.ArrangeStatusesAsync(
            ReciprocalGroups("Group"),
            s_createdTwice,
            cancellationToken);

        var entry = result
            .RootElement
            .GetProperty("Operations")[index];

        var location = new Uri(Assert.IsType<string>(Text(entry, "location"), exactMatch: false), UriKind.Absolute);

        // Act
        using var read = await host.Client.GetAsync(
            new Uri(location.PathAndQuery, UriKind.Relative),
            cancellationToken);

        using var current = JsonDocument.Parse(await read.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(Text(entry, "version"), read.Headers.ETag?.ToString());
        Assert.True(JsonElement.DeepEquals(entry.GetProperty("response"), current.RootElement));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task GetStoredGroup_AfterReciprocalBulkCreates_ExposesTheOtherGroupToTheOwningScopeOnly(
        int index
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = true;
        using var result = await host.ArrangeStatusesAsync(
            ReciprocalGroups("Group"),
            s_createdTwice,
            cancellationToken);

        var entries = result.RootElement.GetProperty("Operations");
        var group = ResourceId(entries[index]);
        var member = ResourceId(entries[1 - index]);
        foreach (var entry in entries.EnumerateArray())
        {
            await host.ArrangeGetAsync(
                new Uri(Assert.IsType<string>(Text(entry, "location"), exactMatch: false), UriKind.Absolute)
                    .PathAndQuery,
                cancellationToken);
        }

        // Act
        var saved = await host.GetResourceAsync(s_owner, ScimIdentityResourceTypes.Group, group, cancellationToken);
        var otherTenant = await host.GetResourceAsync(
            new ScimProvisioningScope("other", "source", "actor"),
            ScimIdentityResourceTypes.Group,
            group,
            cancellationToken);

        var otherSource = await host.GetResourceAsync(
            new ScimProvisioningScope("one", "other", "actor"),
            ScimIdentityResourceTypes.Group,
            group,
            cancellationToken);

        // Assert
        Assert.Equal(
            member,
            Assert
                .IsType<ScimResourceSnapshot>(saved, exactMatch: false)
                .Resource
                .GetProperty("members")[0]
                .GetProperty("value")
                .GetString());

        Assert.Null(otherTenant);
        Assert.Null(otherSource);
    }

    [Theory]
    [InlineData(true, "User", false, "409", "400")]
    [InlineData(false, "Group", false, "404", "404")]
    [InlineData(true, "Group", true, "500", "500")]
    public async Task PostBulk_ReciprocalGroupCreatesThatCannotResolve_RollsBackTheComponent(
        bool allowGroup,
        string secondType,
        bool rejectEdges,
        string firstStatus,
        string secondStatus
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.AllowGroup = allowGroup;
        if (rejectEdges)
        {
            await host.ExecuteSqlAsync(RejectEdgeSql, cancellationToken);
        }

        // Act
        using var result = await host.PostAsync(ReciprocalGroups(secondType), cancellationToken);
        var entries = result.Operations;
        var anyRecords = await host.AnyAsync<ScimResourceRecord>(cancellationToken);
        var anyReservations = await host.AnyAsync<ScimIdentityReservation>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);
        var anyMembers = await host.AnyAsync<ScimGroupMemberRecord>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(firstStatus, Text(entries[0], "status"));
        Assert.Equal(secondStatus, Text(entries[1], "status"));
        Assert.DoesNotContain("private-edge-detail", entries.GetRawText(), StringComparison.Ordinal);
        Assert.False(anyRecords);
        Assert.False(anyReservations);
        Assert.False(anyJournal);
        Assert.False(anyMembers);
    }

    private static string ReciprocalGroups(
        string secondType
    ) => ReciprocalGroup("first", "second", "Group") + "," + ReciprocalGroup("second", "first", secondType);

    private static string ReciprocalGroup(
        string own,
        string other,
        string type
    ) => JsonSerializer.Serialize(
        new
        {
            method = "POST",
            path = "/Groups",
            bulkId = own,
            data = new
            {
                schemas = new[] { ScimIdentitySchemas.Group.Id },
                displayName = own,
                members = new[]
                {
                    new
                    {
                        value = "bulkId:" + other,
                        type,
                    },
                },
            },
        });
}
