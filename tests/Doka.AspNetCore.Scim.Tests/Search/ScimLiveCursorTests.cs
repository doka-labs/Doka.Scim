using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>Cursor walks over data that changes between two pages, and the state the cursors leave behind.</summary>
public sealed class ScimLiveCursorTests
{
    private const string Request = """{"count":2,"sortBy":"userName"}""";

    [Fact]
    public async Task Search_UserAddedBehindThePosition_IsReturnedByTheNextPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var first = await PageAsync(host, null, cancellationToken);
        await host.CreateUserAsync("carl", cancellationToken);

        // Act
        var next = await PageAsync(host, ScimCursorRequests.Next(first), cancellationToken);

        // Assert
        Assert.Equal(["carl", "carol"], ScimCursorRequests.Values(next));
    }

    [Fact]
    public async Task Search_UserAddedBeforeThePosition_IsMissedByTheWalk()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var first = await PageAsync(host, null, cancellationToken);
        await host.CreateUserAsync("aaron", cancellationToken);

        // Act
        var next = await PageAsync(host, ScimCursorRequests.Next(first), cancellationToken);

        // Assert
        Assert.Equal(["carol", "dave"], ScimCursorRequests.Values(next));
        Assert.Equal(5, ScimCursorRequests.Total(next));
    }

    [Fact]
    public async Task Search_SortValueMovedBehindThePosition_RepeatsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var first = await PageAsync(host, null, cancellationToken);
        await RenameAsync(host, first, "carla", cancellationToken);

        // Act
        var next = await PageAsync(host, ScimCursorRequests.Next(first), cancellationToken);

        // Assert
        Assert.Equal(["carla", "carol"], ScimCursorRequests.Values(next));
        Assert.Equal(
            ScimCursorRequests
                .Values(first, "id")[0],
            ScimCursorRequests
                .Values(next, "id")[0]);
    }

    [Fact]
    public async Task Search_ReplayedCursorAfterAChange_ReturnsTheCurrentPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var first = await PageAsync(host, null, cancellationToken);
        await PageAsync(host, ScimCursorRequests.Next(first), cancellationToken);
        await host.CreateUserAsync("carl", cancellationToken);

        // Act
        var replay = await PageAsync(host, ScimCursorRequests.Next(first), cancellationToken);

        // Assert
        Assert.Equal(["carl", "carol"], ScimCursorRequests.Values(replay));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_CursorOnARestartedHostWithARotatedKey_ReturnsTheNextPage(
        bool reference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var ring = new ScimTestKeyRing();
        var clock = new TestClock();
        await using var host = await StartAsync(Policy(ring, clock, reference), cancellationToken);
        var first = await PageAsync(host, null, cancellationToken);
        await ring.RotateAsync();
        await using var restarted = await ScimCursorRequests.StartAsync(
            Policy(ring, clock, reference, host.Database),
            cancellationToken);

        // Act
        var second = await PageAsync(restarted, ScimCursorRequests.Next(first), cancellationToken);
        var back = await PageAsync(restarted, ScimCursorRequests.Previous(second), cancellationToken);

        // Assert
        Assert.Equal(["carol", "dave"], ScimCursorRequests.Values(second));
        Assert.Equal(["alice", "bob"], ScimCursorRequests.Values(back));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_ExpiredCursorOnARestartedHost_Returns400ExpiredCursor(
        bool reference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var ring = new ScimTestKeyRing();
        var clock = new TestClock();
        await using var host = await StartAsync(Policy(ring, clock, reference), cancellationToken);
        var first = await PageAsync(host, null, cancellationToken);
        await using var restarted = await ScimCursorRequests.StartAsync(
            Policy(ring, clock, reference, host.Database),
            cancellationToken);

        clock.Now += TimeSpan.FromMinutes(16);

        // Act
        var answer = await ScimCursorRequests.SearchAsync(
            restarted,
            false,
            ScimCursorRequests.With(ScimCursorRequests.Json(Request), ScimCursorRequests.Next(first)),
            cancellationToken);

        // Assert
        ScimCursorRequests.AssertError(answer, HttpStatusCode.BadRequest, "expiredCursor");
    }

    [Theory]
    [InlineData(5, HttpStatusCode.OK)]
    [InlineData(16, HttpStatusCode.BadRequest)]
    public async Task Search_CursorAfterTheLifetimeSettingChanged_KeepsItsOriginalExpiry(
        int minutes,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var ring = new ScimTestKeyRing();
        var clock = new TestClock();
        var policy = Policy(ring, clock, false);
        await using var host = await StartAsync(policy, cancellationToken);
        var first = await PageAsync(host, null, cancellationToken);
        policy.SearchGrant = new ScimSearchGrant(
            null,
            "live",
            new ScimSearchOptions
            {
                CursorLifetime = TimeSpan.FromMinutes(
                    minutes == 5
                        ? 1
                        : 60),
            });

        clock.Now += TimeSpan.FromMinutes(minutes);

        // Act
        var (status, _) = await ScimCursorRequests.SearchAsync(
            host,
            false,
            ScimCursorRequests.With(ScimCursorRequests.Json(Request), ScimCursorRequests.Next(first)),
            cancellationToken);

        // Assert
        Assert.Equal(expected, status);
    }

    [Fact]
    public async Task Search_IssuingAReferenceCursor_RemovesTheExpiredState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var ring = new ScimTestKeyRing();
        var clock = new TestClock();
        await using var host = await StartAsync(Policy(ring, clock, true), cancellationToken);
        await PageAsync(host, null, cancellationToken);
        var stored = await host.CountAsync<ScimCursorReference>(cancellationToken);
        clock.Now += TimeSpan.FromMinutes(16);

        // Act
        await PageAsync(host, null, cancellationToken);

        // Assert
        Assert.Equal(stored, await host.CountAsync<ScimCursorReference>(cancellationToken));
    }

    [Fact]
    public async Task Search_PurgeDuringAContinuation_KeepsTheLiveState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var ring = new ScimTestKeyRing();
        await using var host = await StartAsync(Policy(ring, new TestClock(), true), cancellationToken);
        var first = await PageAsync(host, null, cancellationToken);

        // Act
        var purge = PurgeAsync(host, cancellationToken);
        var next = await PageAsync(host, ScimCursorRequests.Next(first), cancellationToken);
        await purge;
        var replay = await PageAsync(host, ScimCursorRequests.Next(first), cancellationToken);

        // Assert
        Assert.Equal(["carol", "dave"], ScimCursorRequests.Values(next));
        Assert.Equal(["carol", "dave"], ScimCursorRequests.Values(replay));
    }

    [Fact]
    public async Task Search_IssuingAndPurgingAReferenceCursor_LeavesResourcesAndJournalUnchanged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var ring = new ScimTestKeyRing();
        var clock = new TestClock();
        await using var host = await StartAsync(Policy(ring, clock, true), cancellationToken);
        var before = await StoredAsync(host, cancellationToken);

        // Act
        await PageAsync(host, null, cancellationToken);
        clock.Now += TimeSpan.FromMinutes(16);
        var purged = await PurgeAsync(host, cancellationToken);

        // Assert
        Assert.NotEqual(0, purged);
        Assert.Equal(before, await StoredAsync(host, cancellationToken));
    }

    private static async Task<int> PurgeAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        await using var scope = host.Services.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<IScimCursorMaintenance>()
            .PurgeExpiredAsync(cancellationToken);
    }

    /// <summary>Reads the versions of all users and the sizes of the journal and the outbox.</summary>
    private static async Task<string> StoredAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var users = await host.ReadAsync(
            HttpMethod.Get,
            "/Users?startIndex=1&sortBy=userName",
            HttpStatusCode.OK,
            cancellationToken);

        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var messages = await host.CountAsync<ScimDeliveryMessage>(cancellationToken);

        return users + "|" + journal + "|" + messages;
    }

    private static async Task RenameAsync(
        ScimProviderTestHost host,
        JsonElement page,
        string name,
        CancellationToken cancellationToken
    ) => await host.ReadAsync(
        HttpMethod.Put,
        "/Users/"
        + ScimCursorRequests
            .Values(page, "id")[0],
        HttpStatusCode.OK,
        cancellationToken,
        $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{name}}"}""");

    private static Task<JsonElement> PageAsync(
        ScimProviderTestHost host,
        string? cursor,
        CancellationToken cancellationToken
    ) => ScimCursorRequests.PageAsync(
        host,
        false,
        ScimCursorRequests.With(ScimCursorRequests.Json(Request), cursor),
        cancellationToken);

    private static ScimProviderTestPolicy Policy(
        ScimTestKeyRing ring,
        TimeProvider clock,
        bool reference,
        ScimSqliteFile? database = null
    ) => new()
    {
        SharedDatabase = database,
        SearchGrant = new ScimSearchGrant(null, "live") { ReferenceOnly = reference },
        ConfigureServices = services =>
        {
            ring.Configure(services);
            services.AddSingleton(clock);
        },
    };

    private static Task<ScimProviderTestHost> StartAsync(
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken
    ) => ScimCursorRequests.StartAsync(policy, cancellationToken, "alice", "bob", "carol", "dave");

    private sealed class TestClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
