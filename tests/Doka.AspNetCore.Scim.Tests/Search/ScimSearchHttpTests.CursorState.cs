using System.Net.Http.Headers;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on the protection, storage, revocation and snapshot of cursor state.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    private const string MixedFirstPage = "Users?cursor=&startIndex=1&count=1";

    private static ScimProvisioningScope CursorStateScope { get; } = new("tenant", "source", "actor");

    [Fact]
    public async Task List_CursorOfACustomProtector_UsesTheFramedCursorFormat()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuing = await StartCustomProtectorHostAsync(cancellationToken);

        // Act
        var page = await issuing.PageAsync(MixedFirstPage, "mixed", cancellationToken);

        // Assert
        Assert.StartsWith("dsc2.", CursorOf(page, "nextCursor"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_CursorOfACustomProtectorOnTheIssuingReplica_Continues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuing = await StartCustomProtectorHostAsync(cancellationToken);
        var token = CursorOf(await issuing.PageAsync(MixedFirstPage, "mixed", cancellationToken), "nextCursor");

        // Act
        var reply = await issuing.ReplyAsync(
            "Users?cursor=" + token + "&startIndex=1&count=1",
            "mixed",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task List_CursorOfACustomProtectorOnAReplicaWithAnotherProtector_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var issuing = await StartCustomProtectorHostAsync(cancellationToken);
        var token = CursorOf(await issuing.PageAsync(MixedFirstPage, "mixed", cancellationToken), "nextCursor");
        App.Services.GetRequiredService<FixturePolicies>()
            .Mixed = ScimPaginationMethod.Offset;

        // Act
        var reply = await ReplyAsync("Users?cursor=" + token + "&startIndex=1&count=1", "mixed", cancellationToken);

        // Assert
        Assert.Equal("invalidCursor", reply.ScimType);
    }

    [Fact]
    public async Task List_PayloadOfAnotherDataProtectionPurposeAsCursor_IsIgnoredForTheOffsetPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        App.Services.GetRequiredService<FixturePolicies>()
            .Mixed = ScimPaginationMethod.Offset;

        var unrelated = App
            .Services
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("Independent application cookie")
            .Protect("unrelated");

        // Act
        var reply = await ReplyAsync("Users?cursor=" + unrelated + "&startIndex=1&count=1", "mixed", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal(1, (int?)reply.Body["startIndex"]);
    }

    [Theory]
    [InlineData("tenant", "other", "actor")]
    [InlineData("tenant", "source", "other")]
    public async Task ReadAsync_CursorStateOfAnotherSourceOrActor_FindsNothing(
        string tenant,
        string source,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await SaveLiveAndExpiredCursorStateAsync(cancellationToken);
        await using var second = App.Services.CreateAsyncScope();
        var reader = second.ServiceProvider.GetRequiredService<IScimCursorStateStore>();

        // Act
        var state = await reader.ReadAsync(new ScimProvisioningScope(tenant, source, actor), "live", cancellationToken);

        // Assert
        Assert.Null(state);
    }

    [Fact]
    public async Task PurgeExpiredAsync_OneExpiredAndOneLiveState_PurgesOnlyTheExpiredOne()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await SaveLiveAndExpiredCursorStateAsync(cancellationToken);
        await using var second = App.Services.CreateAsyncScope();
        var reader = second.ServiceProvider.GetRequiredService<IScimCursorStateStore>();

        // Act
        var purged = await second
            .ServiceProvider
            .GetRequiredService<IScimCursorMaintenance>()
            .PurgeExpiredAsync(cancellationToken);

        // Assert
        Assert.Equal(1, purged);
        Assert.Null(await reader.ReadAsync(CursorStateScope, "expired", cancellationToken));
        Assert.Equal(new byte[] { 1, 2, 3 }, await reader.ReadAsync(CursorStateScope, "live", cancellationToken));
    }

    [Fact]
    public async Task List_CursorRevokedByTheHost_IsRejectedAsInvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "a", "b");
        var token = CursorOf(await PageAsync("Users?count=1", "reference", cancellationToken), "nextCursor");
        await using (var control = App.Services.CreateAsyncScope())
        {
            await control
                .ServiceProvider
                .GetRequiredService<IScimCursorAuthorization>()
                .InvalidateAsync(new ScimProvisioningScope("tenant", "source", "reference"), cancellationToken);
        }

        // Act
        var reply = await ReplyAsync("Users?count=1&cursor=" + token, "reference", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("invalidCursor", reply.ScimType);
    }

    [Fact]
    public async Task List_SecondPageUnderAForwardOnlyPolicy_LinksOnlyTheNextPage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateUsersAsync(cancellationToken, "a", "b", "c");
        var token = CursorOf(await PageAsync("Users?count=1", "forward", cancellationToken), "nextCursor");

        // Act
        var page = await PageAsync("Users?count=1&cursor=" + token, "forward", cancellationToken);

        // Assert
        Assert.NotNull(page["nextCursor"]);
        Assert.Null(page["previousCursor"]);
        Assert.Equal(3, (int?)page["totalResults"]);
    }

    [Fact]
    public async Task List_SnapshotContinuationAfterChanges_ReturnsTheRetainedResourceTotalAndVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var snapshot = await ArrangeChangedSnapshotAsync(cancellationToken);

        // Act
        var page = await PageAsync(snapshot.Continuation, "snapshot", cancellationToken);

        // Assert
        Assert.Equal(2, (int?)page["totalResults"]);
        Assert.Equal("bravo", FirstUserName(page));
        Assert.Equal(snapshot.Version, (string?)page["Resources"]?[0]?["meta"]?["version"]);
    }

    [Fact]
    public async Task List_SnapshotContinuationReplayed_ReturnsTheSameVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var snapshot = await ArrangeChangedSnapshotAsync(cancellationToken);
        await PageAsync(snapshot.Continuation, "snapshot", cancellationToken);

        // Act
        var replay = await PageAsync(snapshot.Continuation, "snapshot", cancellationToken);

        // Assert
        Assert.Equal(snapshot.Version, (string?)replay["Resources"]?[0]?["meta"]?["version"]);
    }

    [Fact]
    public async Task List_SnapshotCursorAfterTheViewWasRemoved_IsRejected()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var snapshot = await ArrangeChangedSnapshotAsync(cancellationToken);
        await PageAsync(snapshot.Continuation, "snapshot", cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .View = null;

        // Act
        var reply = await ReplyAsync(snapshot.Continuation, "snapshot", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
    }

    /// <summary>
    /// Starts a host whose cursors use a custom protector and issues mixed cursor pages for two users.
    /// </summary>
    private static async Task<ScimSearchHttpTests> StartCustomProtectorHostAsync(
        CancellationToken cancellationToken
    )
    {
        var issuing = new ScimSearchHttpTests();
        await issuing.StartAsync(
            new SearchHostOptions
            {
                Protection =
                    new CursorTestProtector(new EphemeralDataProtectionProvider().CreateProtector("wrapped")),
            },
            cancellationToken);

        await issuing.CreateUsersAsync(cancellationToken, "first", "second");
        issuing.App.Services.GetRequiredService<FixturePolicies>()
            .Mixed = ScimPaginationMethod.Cursor;

        return issuing;
    }

    /// <summary>Saves a live and an already expired cursor state, relative to the clock of the host.</summary>
    private async Task SaveLiveAndExpiredCursorStateAsync(
        CancellationToken cancellationToken
    )
    {
        var now = App
            .Services
            .GetRequiredService<FixturePolicies>()
            .GetUtcNow();

        await using var first = App.Services.CreateAsyncScope();
        var store = first.ServiceProvider.GetRequiredService<IScimCursorStateStore>();
        await store.SaveAsync(CursorStateScope, "live", [1, 2, 3], now.AddMinutes(5), cancellationToken);
        await store.SaveAsync(CursorStateScope, "expired", [4], now.AddMinutes(-1), cancellationToken);
    }

    /// <summary>
    /// Opens a snapshot view on alpha and bravo, renames bravo, creates another user and returns the continuation
    /// to bravo with the version bravo had before.
    /// </summary>
    private async Task<RetainedSnapshot> ArrangeChangedSnapshotAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateUsersAsync(cancellationToken, "alpha", "bravo");
        var original = await PageAsync("Users?sortBy=userName", "snapshot", cancellationToken);
        var bravo = original["Resources"]?[1] ?? throw new InvalidOperationException("The page holds no bravo.");
        var id = (string?)bravo["id"] ?? throw new InvalidOperationException("Bravo has no id.");
        var version = (string?)bravo["meta"]?["version"];
        App.Services.GetRequiredService<FixturePolicies>()
            .View = new SnapshotFixture(App.Services.GetRequiredService<IServiceScopeFactory>());

        var token = CursorOf(
            await PageAsync("Users?sortBy=userName&count=1", "snapshot", cancellationToken),
            "nextCursor");

        using var change = new HttpRequestMessage(HttpMethod.Patch, new Uri("Users/" + id, UriKind.Relative));
        change.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "snapshot");
        change.Content = new StringContent(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"userName","value":"zulu"}]}""",
            Encoding.UTF8,
            "application/scim+json");

        using var saved = await Client.SendAsync(change, cancellationToken);
        saved.EnsureSuccessStatusCode();
        await CreateAsync("new", cancellationToken);

        return new RetainedSnapshot("Users?sortBy=userName&count=1&cursor=" + token, version);
    }

    /// <summary>The continuation into a snapshot and the version the retained resource had.</summary>
    private sealed record RetainedSnapshot(
        string Continuation,
        string? Version
    );
}
