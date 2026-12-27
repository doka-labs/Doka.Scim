namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string RejectDisplayNameSql = """
        CREATE TRIGGER RejectDisplayName BEFORE UPDATE OF DisplayName ON Bulk_ScimResources
        WHEN NEW.DisplayName = 'rejected' BEGIN SELECT RAISE(ABORT, 'private-pair-detail'); END;
        """;

    // WHY: The journal names the changed attribute but not its value, so the database records each written value.
    private const string RecordDisplayNamesSql = """
        CREATE TABLE WrittenDisplayNames (Position INTEGER PRIMARY KEY AUTOINCREMENT, DisplayName TEXT NULL);
        CREATE TRIGGER RecordDisplayName AFTER UPDATE OF DisplayName ON Bulk_ScimResources
        BEGIN INSERT INTO WrittenDisplayNames (DisplayName) VALUES (NEW.DisplayName); END;
        """;

    [Fact]
    public async Task PostBulk_IndependentPatchesUnderAHostLease_UpdatesBothUsersInSeparateScopes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        await host.ExecuteSqlAsync(RejectDisplayNameSql, cancellationToken);

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, -1), cancellationToken);
        var rows = result.Operations;
        var attempts = host.Isolation.Attempts;
        var held = host.Isolation.Held;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(2, attempts);
        Assert.False(held);
        Assert.All(rows.EnumerateArray(), row => Assert.Equal("200", Text(row, "status")));
        Assert.All(ids, id => Assert.Equal("updated", stored[id].DisplayName));
        Assert.All(ids, id => Assert.Equal(2, stored[id].Revision));
        Assert.DoesNotContain("private-pair-detail", rows.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(4, journal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PostBulk_DatabaseRejectsOneIndependentPatch_Reports500AndKeepsTheOtherUpdate(
        int rejectedIndex
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var ids = await ArrangeTwoUsersAsync(host, cancellationToken);
        await host.ExecuteSqlAsync(RejectDisplayNameSql, cancellationToken);
        var acceptedIndex = 1 - rejectedIndex;

        // Act
        using var result = await host.PostAsync(DisplayNamePatches(ids, rejectedIndex), cancellationToken);
        var rows = result.Operations;
        var failure = rows[rejectedIndex]
            .GetProperty("response");

        var attempts = host.Isolation.Attempts;
        var held = host.Isolation.Held;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Equal(2, attempts);
        Assert.False(held);
        Assert.Equal("500", Text(rows[rejectedIndex], "status"));
        Assert.Equal("500", Text(failure, "status"));
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    failure
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Null(stored[ids[rejectedIndex]].DisplayName);
        Assert.Equal(1, stored[ids[rejectedIndex]].Revision);
        Assert.Equal("200", Text(rows[acceptedIndex], "status"));
        Assert.Equal("updated", stored[ids[acceptedIndex]].DisplayName);
        Assert.Equal(2, stored[ids[acceptedIndex]].Revision);
        Assert.DoesNotContain("private-pair-detail", rows.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(3, journal);
    }

    [Fact]
    public async Task PostBulk_TwoPatchesOfOneResource_AppliesBothInOrderWithoutAHostLease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var id = await ArrangeSingleUserAsync(host, cancellationToken);
        await host.ExecuteSqlAsync(RecordDisplayNamesSql, cancellationToken);

        // Act
        using var updates = await host.PostAsync(
            DisplayNamePatch(id, "First", null) + "," + DisplayNamePatch(id, "Second", null),
            cancellationToken);

        var attempts = host.Isolation.Attempts;
        var stored = await StoredRecordsAsync(host, cancellationToken);
        var written = await host.ReadAsync(
            (db, callbackCancellationToken) => db
                .Database
                .SqlQueryRaw<string>("SELECT DisplayName AS Value FROM WrittenDisplayNames ORDER BY Position")
                .ToArrayAsync(callbackCancellationToken),
            cancellationToken);

        var journal = await host.ReadAsync(
            (db, callbackCancellationToken) => db
                .Set<ScimJournalEntry>()
                .AsNoTracking()
                .OrderBy(entry => entry.Revision)
                .ToArrayAsync(callbackCancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, updates.Status);
        Assert.Equal(s_updatedTwice, Statuses(updates.Operations));
        Assert.Equal(["First", "Second"], written);
        var user = Assert.Single(stored.Values);
        Assert.Equal(id, user.Id);
        Assert.Equal("Second", user.DisplayName);
        Assert.Equal(3, user.Revision);
        Assert.All(journal, entry => Assert.Equal(id, entry.ResourceId));
        Assert.Equal([(null, 1), (1, 2), (2, 3)], journal.Select(entry => (entry.PreviousRevision, entry.Revision)));
        Assert.All(journal.Skip(1), entry => Assert.Equal("displayName", entry.ChangedAttributes));
        Assert.Equal(0, attempts);
    }

    [Fact]
    public async Task PostBulk_FailedVersionAtTheThreshold_SkipsTheLaterPatchOfTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var id = await ArrangeSingleUserAsync(host, cancellationToken);
        using var updates = await host.ArrangeStatusesAsync(
            DisplayNamePatch(id, "First", null) + "," + DisplayNamePatch(id, "Second", null),
            s_updatedTwice,
            cancellationToken);

        // Act
        using var limited = await host.PostAsync(
            DisplayNamePatch(id, "Rejected", "\"unknown\"") + "," + DisplayNamePatch(id, "Never", null),
            1,
            cancellationToken);

        var rows = limited.Operations;
        var stored = await host.ReadAsync(
            (db, callbackCancellationToken) => db
                .Set<ScimResourceRecord>()
                .SingleAsync(callbackCancellationToken),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, limited.Status);
        Assert.Equal("412", Text(rows[0], "status"));
        Assert.Equal("424", Text(rows[1], "status"));
        Assert.Equal("Second", stored.DisplayName);
    }

    private static async Task<string[]> ArrangeTwoUsersAsync(
        BulkHost host,
        CancellationToken cancellationToken
    )
    {
        var ids = new string[2];
        for (var i = 0; i < ids.Length; i++)
        {
            var create = $$$"""{"method":"POST","path":"/Users","bulkId":"u","data":{"schemas":"""
                + $$$"""["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"person{{{i}}}"}}""";

            using var added = await host.ArrangeAsync(create, cancellationToken);
            ids[i] = ResourceId(
                added
                    .RootElement
                    .GetProperty("Operations")[0]);
        }

        return ids;
    }

    private static async Task<string> ArrangeSingleUserAsync(
        BulkHost host,
        CancellationToken cancellationToken
    )
    {
        using var created = await host.ArrangeAsync(
            """{"method":"POST","path":"/Users","bulkId":"u","data":{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"single"}}""",
            cancellationToken);

        return ResourceId(
            created
                .RootElement
                .GetProperty("Operations")[0]);
    }

    private static string DisplayNamePatches(
        string[] ids,
        int rejectedIndex
    ) => string.Join(
        ',',
        ids.Select((id, index) => JsonSerializer.Serialize(
            new
            {
                method = "PATCH",
                path = "/Users/" + id,
                data = new
                {
                    schemas = s_patchSchemas,
                    Operations = new[]
                    {
                        new
                        {
                            op = "replace",
                            path = "displayName",
                            value = index == rejectedIndex
                                ? "rejected"
                                : "updated",
                        },
                    },
                },
            })));

    private static string DisplayNamePatch(
        string id,
        string value,
        string? version
    ) => "{\"method\":\"PATCH\",\"path\":\"/Users/"
        + id
        + "\","
        + (version is null
            ? ""
            : "\"version\":" + JsonSerializer.Serialize(version) + ",")
        + "\"data\":{\"schemas\":[\"urn:ietf:params:scim:api:messages:2.0:PatchOp\"],"
        + "\"Operations\":[{\"op\":\"replace\",\"path\":\"displayName\",\"value\":\""
        + value
        + "\"}]}}";

    private static Task<Dictionary<string, ScimResourceRecord>> StoredRecordsAsync(
        BulkHost host,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        (db, callbackCancellationToken) => db
            .Set<ScimResourceRecord>()
            .ToDictionaryAsync(row => row.Id, callbackCancellationToken),
        cancellationToken);
}
