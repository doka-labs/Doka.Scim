using System.Text.Json.Nodes;
using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Cursor walks over HTTP across two host instances that share the database and the key ring, and the order a host
/// configures for requests without a sort of their own.
/// </summary>
public abstract partial class ScimLiveCursorSpecification<TServer>
{
    private const string Source = "instances";
    private const string InvalidCursor = "invalidCursor";

    private static string[] Names => ScimLiveCursorValues.InstanceNames;

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task Page_ReferenceCursorOnASecondInstance_WalksForwardAndBackward(
        int databaseLevel,
        int efLevel,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var settings = new CursorSettings { ReferenceOnly = true };
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var first = await StartWithUsersAsync(database, settings, cancellationToken);
        await using var second = await first.StartInstanceAsync(Source, settings, cancellationToken);
        var start = await UsersAsync(first, post, null);

        // Act
        var middle = await UsersAsync(second, post, Cursor(start, "nextCursor"));
        var last = await UsersAsync(first, post, Cursor(middle, "nextCursor"));
        var back = await UsersAsync(second, post, Cursor(last, "previousCursor"));

        // Assert
        Assert.Equal(["a1", "b2"], UserNames(start));
        Assert.Equal(["c3", "d4"], UserNames(middle));
        Assert.Equal(["e5"], UserNames(last));
        Assert.Equal(["c3", "d4"], UserNames(back));
        Assert.False(last.Body.TryGetProperty("nextCursor", out _));
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task Page_ReferenceCursorAfterItsStateIsLost_Returns400InvalidCursor(
        int databaseLevel,
        int efLevel,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var settings = new CursorSettings { ReferenceOnly = true };
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartWithUsersAsync(database, settings, cancellationToken);
        var start = await UsersAsync(host, post, null);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope
                .ServiceProvider
                .GetRequiredService<CursorContext>()
                .Set<ScimCursorReference>()
                .ExecuteDeleteAsync(cancellationToken);
        }

        // Act
        var reply = await UsersAsync(host, post, Cursor(start, "nextCursor"));

        // Assert
        AssertInvalidCursor(reply);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task Page_ReferenceCursorOnAnInstanceWithOtherKeys_Returns503(
        int databaseLevel,
        int efLevel,
        bool post
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var settings = new CursorSettings { ReferenceOnly = true };
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var first = await StartWithUsersAsync(database, settings, cancellationToken);
        await using var second = await first.StartInstanceAsync(
            Source,
            settings with { Keys = new ScimRetainedKeyRing() },
            cancellationToken);

        var start = await UsersAsync(first, post, null);

        // Act
        var reply = await UsersAsync(second, post, Cursor(start, "nextCursor"));

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.False(reply.Body.TryGetProperty("Resources", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task Page_HostDefaultOrderWithoutARequestedSort_StartsWithTheLastUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartWithUsersAsync(database, Ordered("userName", true), cancellationToken);

        // Act
        var names = await WalkAsync(host, "Users?count=2");

        // Assert
        Assert.Equal(Names.Reverse(), names);
    }

    [Theory]
    [DatabaseLines]
    public async Task Page_RequestedSortUnderAHostDefaultOrder_UsesTheRequestedSort(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartWithUsersAsync(database, Ordered("userName", true), cancellationToken);

        // Act
        var names = await WalkAsync(host, "Users?count=2&sortBy=userName");

        // Assert
        Assert.Equal(Names, names);
    }

    [Theory]
    [DatabaseLines("ascending", false)]
    [DatabaseLines("descending", true)]
    public async Task Page_SortOrderWithoutSortByUnderAHostDefaultOrder_AppliesToTheHostSort(
        int databaseLevel,
        int efLevel,
        string sortOrder,
        bool reversed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartWithUsersAsync(database, Ordered("userName", !reversed), cancellationToken);

        // Act
        var names = await WalkAsync(host, "Users?count=2&sortOrder=" + sortOrder);

        // Assert
        Assert.Equal(
            reversed
                ? Names.Reverse()
                : Names,
            names);
    }

    [Theory]
    [DatabaseLines]
    public async Task Page_HostDefaultOrderByCreationWithEqualTimes_ReturnsEachUserOnceByIdWithinATime(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await StartWithUsersAsync(database, Ordered("meta.created", false), cancellationToken);
        await using var scope = host.Services.CreateAsyncScope();
        var records = scope
            .ServiceProvider
            .GetRequiredService<CursorContext>()
            .Set<ScimResourceRecord>();

        await records.ExecuteUpdateAsync(
            setters => setters.SetProperty(row => row.CreatedUtcTicks, DateTime.UnixEpoch.Ticks),
            cancellationToken);

        var ids = await records
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        // Act
        var visited = await WalkAsync(host, "Users?count=2", "id");

        // Assert
        Assert.Equal(ids.Order(StringComparer.Ordinal), visited);
    }

    private static CursorSettings Ordered(
        string sortBy,
        bool descending
    ) => new()
    {
        Options = new ScimSearchOptions
        {
            DefaultSortBy = sortBy,
            DefaultSortDescending = descending,
        },
    };

    private static async Task<CursorHost> StartWithUsersAsync(
        ScimTestDatabase database,
        CursorSettings settings,
        CancellationToken cancellationToken
    )
    {
        var host = await CursorHost.StartAsync(database, Source, settings, cancellationToken);
        foreach (var name in Names)
        {
            await host.RequireAsync(
                HttpMethod.Post,
                "Users",
                new
                {
                    schemas = new[] { ScimIdentityResourceTypes.User.BaseSchema.Id },
                    userName = name,
                });
        }

        return host;
    }

    private static Task<Reply> UsersAsync(
        CursorHost host,
        bool post,
        string? cursor
    )
    {
        if (!post)
        {
            return host.CallAsync(
                HttpMethod.Get,
                "Users?count=2&sortBy=userName&cursor=" + Uri.EscapeDataString(cursor ?? string.Empty));
        }

        var body = new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:SearchRequest"),
            ["count"] = 2,
            ["sortBy"] = "userName",
            ["cursor"] = cursor ?? string.Empty,
        };

        return host.CallAsync(HttpMethod.Post, "Users/.search", body);
    }

    /// <summary>Follows the forward cursors of a list query and returns one attribute of every resource.</summary>
    private static async Task<string[]> WalkAsync(
        CursorHost host,
        string query,
        string attribute = "userName"
    )
    {
        List<string> values = [];
        var cursor = string.Empty;
        while (values.Count <= Names.Length)
        {
            var page = await host.RequireAsync(HttpMethod.Get, query + "&cursor=" + Uri.EscapeDataString(cursor));

            values.AddRange(Values(page, attribute));
            if (!page.TryGetProperty("nextCursor", out var next))
            {
                break;
            }

            cursor = next.GetString() ?? string.Empty;
        }

        return values.ToArray();
    }

    private static string[] UserNames(
        Reply page
    ) => Values(page.Body, "userName");

    private static string[] Values(
        JsonElement page,
        string attribute
    ) => page
        .GetProperty("Resources")
        .EnumerateArray()
        .Select(row => row
                .GetProperty(attribute)
                .GetString()
            ?? string.Empty)
        .ToArray();

    private static string? Cursor(
        Reply page,
        string name
    ) => page
        .Body
        .GetProperty(name)
        .GetString();

    private static void AssertInvalidCursor(
        Reply reply
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal(
            InvalidCursor,
            reply
                .Body
                .GetProperty("scimType")
                .GetString());
    }
}
