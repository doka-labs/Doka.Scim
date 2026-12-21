using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Importing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// What a SCIM client reads over HTTP after a file run: the resource with its location, its entity tag and its
/// manager, filters on the written values and cursor pages over the written users.
/// </summary>
public abstract partial class ScimFileChannelSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task Get_UserAFileCreated_ReturnsItWithItsLocationAndEntityTag(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await FileHttpHost.StartAsync(database, cancellationToken);
        var id = Assert.Single((await host.RunAsync(Person(1, "1001", "anna", "Anna"))).Results)
            .ResourceId;

        // Act
        var reply = await host.CallAsync(HttpMethod.Get, "Users/" + id);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        var meta = reply.Body.GetProperty("meta");
        Assert.Equal(
            (FileHttpHost.ServiceBase + "Users/" + id, "1001", "anna"),
            (meta
                .GetProperty("location")
                .GetString(), reply
                .Body
                .GetProperty("externalId")
                .GetString(), reply
                .Body
                .GetProperty("userName")
                .GetString()));

        Assert.Equal(
            meta
                .GetProperty("version")
                .GetString(),
            reply.ETag?.ToString());
    }

    [Theory]
    [DatabaseLines]
    public async Task Get_RevalidationAfterAFileRun_Returns304WhenUnchangedAnd200WithANewTagWhenChanged(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await FileHttpHost.StartAsync(database, cancellationToken);
        var id = Assert.Single((await host.RunAsync(Person(1, "1001", "anna", "Anna"))).Results)
            .ResourceId;

        var first = await host.CallAsync(HttpMethod.Get, "Users/" + id);

        // Act
        await host.RunAsync(Person(1, "1001", "anna", "Anna"));
        var unchanged = await host.CallAsync(HttpMethod.Get, "Users/" + id, ifNoneMatch: first.ETag);
        await host.RunAsync(Person(1, "1001", "anna", "Anna Renamed"));
        var changed = await host.CallAsync(HttpMethod.Get, "Users/" + id, ifNoneMatch: first.ETag);

        // Assert
        Assert.Equal((HttpStatusCode.NotModified, HttpStatusCode.OK), (unchanged.Status, changed.Status));

        Assert.NotEqual(first.ETag, changed.ETag);
        Assert.Equal(
            "Anna Renamed",
            changed
                .Body
                .GetProperty("displayName")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task Filter_ValueAFileWrote_FindsOnlyThatUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await FileHttpHost.StartAsync(database, cancellationToken);
        var report = await host.RunAsync(Person(1, "1001", "anna", "Anna"), Person(2, "1002", "ben", "Ben"));

        // Act
        var reply = await host.CallAsync(
            HttpMethod.Get,
            "Users?filter=" + Uri.EscapeDataString("displayName eq \"Ben\""));

        // Assert
        Assert.Equal(
            1,
            reply
                .Body
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            report.Results[1].ResourceId,
            reply
                .Body
                .GetProperty("Resources")[0]
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CursorPage_UsersAFileCreated_PagesThemSortedForwardAndBack(
        int databaseLevel,
        int efLevel,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await FileHttpHost.StartAsync(database, cancellationToken);
        await host.RunAsync(
            Person(1, "1003", "cleo", "Cleo"),
            Person(2, "1001", "anna", "Anna"),
            Person(3, "1002", "ben", "Ben"));

        // Act
        var first = await PageAsync(host, post, null);
        var second = await PageAsync(
            host,
            post,
            first
                .GetProperty("nextCursor")
                .GetString());

        var back = await PageAsync(
            host,
            post,
            second
                .GetProperty("previousCursor")
                .GetString());

        // Assert
        Assert.Equal(("anna,ben", "cleo", "anna,ben"), (UserNames(first), UserNames(second), UserNames(back)));

        Assert.All(
            new[] { first, second, back },
            page => Assert.Equal(
                3,
                page
                    .GetProperty("totalResults")
                    .GetInt32()));

        Assert.False(second.TryGetProperty("nextCursor", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task Get_ManagerAFileWrote_ReturnsTheManagerWithItsDisplayName(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await FileHttpHost.StartAsync(database, cancellationToken);
        var boss = Assert.Single((await host.RunAsync(Person(1, "1001", "anna", "Anna"))).Results)
                .ResourceId
            ?? string.Empty;

        var report = await host.RunAsync(Person(1, "1001", "anna", "Anna"), Person(2, "1002", "ben", "Ben", boss));

        // Act
        var reply = await host.CallAsync(HttpMethod.Get, "Users/" + report.Results[1].ResourceId);

        // Assert
        var manager = reply
            .Body
            .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
            .GetProperty("manager");

        Assert.Equal(
            (boss, "Anna"),
            (manager
                .GetProperty("value")
                .GetString(), manager
                .GetProperty("displayName")
                .GetString()));
    }

    [Theory]
    [DatabaseLines]
    public async Task Get_GroupAFileCreated_ReferencesTheUserBothWays(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await FileHttpHost.StartAsync(database, cancellationToken);
        var report = await host.RunAsync([Person(1, "1001", "anna", "Anna")], [Group(1, "g-1", "Staff", "1001")]);

        var user = report.Results[0].ResourceId;
        var group = report.Results[1].ResourceId;

        // Act
        var groupReply = await host.CallAsync(HttpMethod.Get, "Groups/" + group);
        var userReply = await host.CallAsync(HttpMethod.Get, "Users/" + user);

        // Assert
        var member = Assert.Single(
            groupReply
                .Body
                .GetProperty("members")
                .EnumerateArray());

        var membership = Assert.Single(
            userReply
                .Body
                .GetProperty("groups")
                .EnumerateArray());

        Assert.Equal(
            (user, group),
            (member
                .GetProperty("value")
                .GetString(), membership
                .GetProperty("value")
                .GetString()));
    }

    private static ScimSourceRow Person(
        long position,
        string number,
        string login,
        string name,
        string? manager = null
    )
    {
        var record = new JsonObject
        {
            ["number"] = number,
            ["login"] = login,
            ["name"] = name,
        };

        if (manager is not null)
        {
            record["manager"] = manager;
        }

        return new ScimSourceRow(position, JsonSerializer.SerializeToElement(record));
    }

    /// <summary>Reads one page of two users sorted by userName, by GET or by POST to <c>.search</c>.</summary>
    private static async Task<JsonElement> PageAsync(
        FileHttpHost host,
        bool post,
        string? cursor
    )
    {
        Reply reply;
        if (post)
        {
            var body = new JsonObject
            {
                ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:SearchRequest"),
                ["count"] = 2,
                ["sortBy"] = "userName",
                ["cursor"] = cursor ?? string.Empty,
            };

            reply = await host.CallAsync(HttpMethod.Post, "Users/.search", body);
        }
        else
        {
            reply = await host.CallAsync(
                HttpMethod.Get,
                "Users?count=2&sortBy=userName&cursor=" + Uri.EscapeDataString(cursor ?? string.Empty));
        }

        Assert.Equal(HttpStatusCode.OK, reply.Status);

        return reply.Body;
    }

    private static string UserNames(
        JsonElement page
    ) => string.Join(
        ",",
        page
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(user => user
                .GetProperty("userName")
                .GetString()));
}
