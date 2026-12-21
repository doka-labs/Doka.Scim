using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceGrantSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string DeactivatePatch =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"active","value":false}]}""";

    protected ScimDeviceGrantSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task GetDevices_PeerWithReadGrants_PagesBothDevicesWithACursor(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var first = await host.ReadAsync("Devices?count=1&attributes=id,active", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal(
            2,
            first
                .Body
                .GetProperty("totalResults")
                .GetInt32());

        Assert.False(
            string.IsNullOrEmpty(
                first
                    .Body
                    .GetProperty("nextCursor")
                    .GetString()));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileCreatorAsync_SameRetirementOnTwoConnectionsAtOnce_AppliesItOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartGrantHostAsync(databaseLevel, efLevel, cancellationToken);
        await host.QueuePatchesAsync(cancellationToken);

        // Act
        await host.ApplyRetirementTwiceAsync(cancellationToken);

        // Assert
        Assert.Equal("4", await host.Grants.GetAsync(ScimDeviceGrantValues.Peer, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetDevices_CursorFromBeforeTheRetirement_Returns400InvalidCursor(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await RetireCreatorAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var stale = await host.ReadAsync(
            "Devices?count=1&attributes=id,active&cursor=" + Uri.EscapeDataString(host.Cursor),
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
    public async Task GetDevices_AfterTheRetirement_CountsNoDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await RetireCreatorAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var page = await host.ReadAsync("Devices?count=0&startIndex=1", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Equal(
            0,
            page
                .Body
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [DatabaseLines]
    public async Task GetDevice_AfterTheRetirement_Returns404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await RetireCreatorAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        var device = await host.ReadAsync("Devices/" + host.Ids[0] + "?attributes=id,active", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, device.Status);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task GetAsyncResult_PatchQueuedBeforeTheRetirement_Completes404(
        int databaseLevel,
        int efLevel,
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await RetireCreatorAsync(databaseLevel, efLevel, cancellationToken);
        host.Authority.ReleaseWorker.SetResult();

        // Act
        var result = await host.WaitForResultAsync(
            bulk
                ? "AsyncResults/" + host.PendingBulk + "/0"
                : "AsyncResults/" + host.PendingOne,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.Status);
        var claims = await ScimSetCodec.VerifyAsync(result.Body, "issuer", "idp", host.Authority.Key);
        Assert.Equal(
            "404",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task PostBulk_PatchAfterTheRetirement_RejectsThePartWith404(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CompleteQueuedPatchesAsync(databaseLevel, efLevel, cancellationToken);
        using var bulk = new StringContent(host.BulkBody, Encoding.UTF8, "application/scim+json");

        // Act
        using var response = await host.Client.PostAsync(new Uri("Bulk", UriKind.Relative), bulk, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = JsonSerializer.Deserialize<JsonElement>(
            await response.Content.ReadAsByteArrayAsync(cancellationToken));

        Assert.Equal(
            "404",
            result
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileCreatorAsync_CorrectedDecisionAfterAGrantWasWithdrawn_RestoresOnlyTheStillGrantedDevice(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await WithdrawFirstGrantAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        await host.Grants.ReconcileCreatorAsync(ScimDeviceGrantValues.Admin, host.CorrectedDecision, cancellationToken);

        // Assert
        var page = await host.ReadAsync("Devices?count=0&startIndex=1", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Equal(
            1,
            page
                .Body
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await host.ReadAsync("Devices/" + host.Ids[0], cancellationToken)).Status);

        var kept = await host.ReadAsync("Devices/" + host.Ids[1] + "?attributes=active", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, kept.Status);
        Assert.True(
            kept
                .Body
                .GetProperty("active")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines]
    public async Task ReconcileCreatorAsync_CorrectedDecisionAfterAGrantWasWithdrawn_JournalsOnlyTheCreations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await WithdrawFirstGrantAsync(databaseLevel, efLevel, cancellationToken);

        // Act
        await host.Grants.ReconcileCreatorAsync(ScimDeviceGrantValues.Admin, host.CorrectedDecision, cancellationToken);

        // Assert
        Assert.Equal(
            2,
            await host
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    /// <summary>Throws when an arranged step did not end with the expected outcome.</summary>
    private static void RequireOutcome<T>(
        T expected,
        T actual
    )
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                "The arranged step ended with " + actual + " instead of " + expected + ".");
        }
    }
}
