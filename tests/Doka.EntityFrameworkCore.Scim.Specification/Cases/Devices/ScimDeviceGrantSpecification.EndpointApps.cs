using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceGrantSpecification<TServer>
{
    private const string RenamePatch = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"applicationName","value":"renamed"}]}""";

    [Theory]
    [DatabaseLines("Devices/.search", "stranger", 0)]
    [DatabaseLines(".search", "stranger", 0)]
    [DatabaseLines("Devices/.search", "peer", 2)]
    [DatabaseLines(".search", "peer", 2)]
    public async Task PostSearch_Actor_FindsOnlyTheGrantedDevices(
        int databaseLevel,
        int efLevel,
        string path,
        string actor,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var page = await host.SendAsAsync(
            actor,
            HttpMethod.Post,
            path,
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"]}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Equal(
            expected,
            page
                .Body
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [DatabaseLines("stranger", 0)]
    [DatabaseLines("peer", 2)]
    public async Task GetEndpointApps_Actor_CountsOnlyTheGrantedApps(
        int databaseLevel,
        int efLevel,
        string actor,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(
            databaseLevel,
            efLevel,
            cancellationToken,
            ScimDeviceResourceTypes.EndpointApp);

        // Act
        var page = await host.SendAsAsync(
            actor,
            HttpMethod.Get,
            "EndpointApps?count=0&startIndex=1",
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Equal(
            expected,
            page
                .Body
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [DatabaseLines("EndpointApps/.search", "stranger", 0)]
    [DatabaseLines(".search", "stranger", 0)]
    [DatabaseLines("EndpointApps/.search", "peer", 2)]
    [DatabaseLines(".search", "peer", 2)]
    public async Task PostSearch_Actor_FindsOnlyTheGrantedApps(
        int databaseLevel,
        int efLevel,
        string path,
        string actor,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(
            databaseLevel,
            efLevel,
            cancellationToken,
            ScimDeviceResourceTypes.EndpointApp);

        // Act
        var page = await host.SendAsAsync(
            actor,
            HttpMethod.Post,
            path,
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"]}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Equal(
            expected,
            page
                .Body
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [DatabaseLines]
    public async Task GetEndpointApps_CursorOfThePeer_ReturnsTheSecondApp(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(
            databaseLevel,
            efLevel,
            cancellationToken,
            ScimDeviceResourceTypes.EndpointApp);

        // Act
        var second = await host.ReadAsync(
            "EndpointApps?count=1&cursor=" + Uri.EscapeDataString(host.Cursor),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, second.Status);
        Assert.Single(
            second
                .Body
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.False(second.Body.TryGetProperty("nextCursor", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetEndpointApps_CursorFromBeforeTheRetirement_Returns400InvalidCursor(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await RetireCreatorAsync(
            databaseLevel,
            efLevel,
            cancellationToken,
            ScimDeviceResourceTypes.EndpointApp);

        // Act
        var stale = await host.ReadAsync(
            "EndpointApps?count=1&cursor=" + Uri.EscapeDataString(host.Cursor),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, stale.Status);
        Assert.Equal(
            "invalidCursor",
            stale
                .Body
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task GetEndpointApp_ActorWithoutAGrant_Returns404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(
            databaseLevel,
            efLevel,
            cancellationToken,
            ScimDeviceResourceTypes.EndpointApp);

        // Act
        var app = await host.SendAsAsync(
            "stranger",
            HttpMethod.Get,
            "EndpointApps/" + host.Ids[0],
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, app.Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task GetEndpointApp_DelegatedReader_ReceivesTheClientToken(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(
            databaseLevel,
            efLevel,
            cancellationToken,
            ScimDeviceResourceTypes.EndpointApp);

        // Act
        var app = await host.ReadAsync("EndpointApps/" + host.Ids[0], cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, app.Status);
        Assert.False(
            string.IsNullOrEmpty(
                app
                    .Body
                    .GetProperty("clientToken")
                    .GetString()));
    }

    [Theory]
    [DatabaseLines("stranger", "404")]
    [DatabaseLines("peer", "200")]
    public async Task PostBulk_EndpointAppPatchByAnActor_FollowsTheGrant(
        int databaseLevel,
        int efLevel,
        string actor,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(
            databaseLevel,
            efLevel,
            cancellationToken,
            ScimDeviceResourceTypes.EndpointApp);

        // Act
        var reply = await host.SendAsAsync(actor, HttpMethod.Post, "Bulk", host.BulkBody, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal(
            status,
            reply
                .Body
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task GetAsyncResult_EndpointAppPatchQueuedBeforeTheRetirement_Completes404(
        int databaseLevel,
        int efLevel,
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await RetireCreatorAsync(
            databaseLevel,
            efLevel,
            cancellationToken,
            ScimDeviceResourceTypes.EndpointApp);

        host.Authority.ReleaseWorker.SetResult();

        // Act
        var result = await host.WaitForResultAsync(
            bulk
                ? "AsyncResults/" + host.PendingBulk + "/0"
                : "AsyncResults/" + host.PendingOne,
            cancellationToken);

        // Assert
        Assert.Equal("404", StatusOf(host, result));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsyncResult_EndpointAppPatchByTheDelegatedPeer_Completes200(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(
            databaseLevel,
            efLevel,
            cancellationToken,
            ScimDeviceResourceTypes.EndpointApp);

        await host.QueuePatchesAsync(cancellationToken);
        host.Authority.ReleaseWorker.SetResult();

        // Act
        var result = await host.WaitForResultAsync("AsyncResults/" + host.PendingOne, cancellationToken);

        // Assert
        Assert.Equal("200", StatusOf(host, result));
    }

    [Theory]
    [DatabaseLines]
    public async Task ChangeAsync_GrantPausedAndResumed_OffersNoResourceChangeToTheEventFeeds(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(databaseLevel, efLevel, cancellationToken);
        var offered = host.Authority.Changes.Count;

        // Act
        await host.ChangeGrantAsync(2, paused: true, cancellationToken);
        await host.ChangeGrantAsync(3, paused: false, cancellationToken);

        // Assert
        Assert.Equal(2, offered);
        Assert.Equal(offered, host.Authority.Changes.Count);
    }

    private static string? StatusOf(
        GrantHost host,
        GrantResult result
    )
    {
        RequireOutcome(HttpStatusCode.OK, result.Status);
        var claims = ScimSetCodec.Verify(result.Body, "issuer", "idp", host.Authority.Key);

        return claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse)
            .GetProperty("status")
            .GetString();
    }
}
