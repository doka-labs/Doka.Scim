using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

/// <summary>
///     What an acknowledgment promises: a stored original that the receiver can read again for the agreed time, and
///     nothing about its processing.
/// </summary>
public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task PostPush_ValidEvent_Returns202WithoutABodyBeforeAnyProcessing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Process, cancellationToken)).Feed;

        // Act
        using var response = await host.PostSetAsync(original, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            id,
            Assert.Single(
                await host
                    .Scoped<IScimSetProcessingStore>()
                    .PendingAsync(feed, 5, cancellationToken)));

        Assert.Equal(0, await host.Db.Applied.CountAsync(cancellationToken));
    }

    // WHY: The publisher forgets an event after the 202. A receiver that could not store it must not send one.
    // https://www.rfc-editor.org/rfc/rfc8935#section-2.2
    [Fact]
    public async Task PostPush_ReceiptStoreFails_Returns500AndLeavesNoReceipt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var token = SignEvents(host, (ScimEventUris.FeedAdd, "{}"));
        await TakeEventTableOfflineAsync(host, cancellationToken);

        // Act
        using var response = await host.PostSetAsync(token, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        await BringEventTableOnlineAsync(host, cancellationToken);
        Assert.Null(await ReceivedAsync(host, token, cancellationToken));
    }

    [Fact]
    public async Task PostPush_RepeatedAfterTheReceiptStoreRecovered_Returns202WithOneReceipt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var token = SignEvents(host, (ScimEventUris.FeedAdd, "{}"));
        await TakeEventTableOfflineAsync(host, cancellationToken);
        using var failed = await host.PostSetAsync(token, cancellationToken);
        await BringEventTableOnlineAsync(host, cancellationToken);

        // Act
        using var response = await host.PostSetAsync(token, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(token, await ReceivedAsync(host, token, cancellationToken));
    }

    // WHY: The receipts of a subject can arrive out of order. The handler of the host decides whether it may apply an
    // event, and a refusal must leave the event pending instead of using it up.
    [Fact]
    public async Task Process_HandlerRefusesAnEventWithAnUnprovenPredecessor_KeepsItPendingWithoutAnEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (first, second, feed) = await ArrangeOrderedReceiptsAsync(host, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ApplyAfterAsync(host, second, first, cancellationToken));

        // Assert
        Assert.IsType<MissingPredecessorException>(failure);
        host.Db.ChangeTracker.Clear();
        Assert.Equal(0, await host.Db.Applied.CountAsync(cancellationToken));
        Assert.Contains(
            second,
            await host
                .Scoped<IScimSetProcessingStore>()
                .PendingAsync(feed, 5, cancellationToken));
    }

    [Fact]
    public async Task Process_EventRefusedBeforeItsPredecessor_IsAppliedAfterThePredecessor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (first, second, feed) = await ArrangeOrderedReceiptsAsync(host, cancellationToken);
        await ArrangeFailureAsync<MissingPredecessorException>(() => ApplyAfterAsync(
            host,
            second,
            first,
            cancellationToken));

        host.Db.ChangeTracker.Clear();
        Arranged(await ApplyOnceAsync(host, first, cancellationToken), "the predecessor was processed");

        // Act
        var processed = await ApplyAfterAsync(host, second, first, cancellationToken);

        // Assert
        Assert.True(processed);
        Assert.Equal(2, await host.Db.Applied.CountAsync(cancellationToken));
        Assert.Empty(
            await host
                .Scoped<IScimSetProcessingStore>()
                .PendingAsync(feed, 5, cancellationToken));
    }

    [Fact]
    public async Task Recover_ReleasedOriginalWithinTheReceiverHold_ReturnsTheOriginal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(HoldOptions(), cancellationToken);
        var (id, original) = await ArrangeReleasedOriginalAsync(host, cancellationToken);
        host.Clock.Advance(TimeSpan.FromHours(23));

        // Act
        var held = await host.Feeds.RecoverAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.Equal(original, held);
    }

    [Fact]
    public async Task Recover_GrantWithdrawnWithinTheReceiverHold_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(HoldOptions(), cancellationToken);
        var (id, _) = await ArrangeReleasedOriginalAsync(host, cancellationToken);
        host.Authority.Withdrawn = (_, operation) => operation == ScimSetFeedOperation.Recover;

        // Act
        var failure = await Record.ExceptionAsync(() => host.Feeds.RecoverAsync(
            host.Actor,
            "account",
            true,
            id,
            cancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Fact]
    public async Task Recover_ReleasedOriginalAfterTheReceiverHold_ReturnsNull()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(HoldOptions(), cancellationToken);
        var (id, _) = await ArrangeReleasedOriginalAsync(host, cancellationToken);
        host.Clock.Advance(TimeSpan.FromHours(24));

        // Act
        var expired = await host.Feeds.RecoverAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.Null(expired);
    }

    [Theory]
    [InlineData("source")]
    [InlineData("receiver")]
    [InlineData("audience")]
    [InlineData("issuer")]
    [InlineData("incarnation")]
    public async Task Recover_FeedWithAnotherBinding_ReturnsNull(
        string binding
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        await host.OriginalAsync("account", id, cancellationToken);
        host.Authority.Rebind = feed => binding switch
        {
            "source" => feed with { Scope = new ScimProvisioningScope(feed.Scope.TenantId, "other", "actor") },
            "receiver" => feed with { ReceiverId = "other" },
            "audience" => feed with { Audience = "other" },
            "issuer" => feed with { Issuer = "other" },
            _ => feed with { Incarnation = "other" },
        };

        // Act
        var recovered = await host.Feeds.RecoverAsync(host.Actor, "account", false, id, cancellationToken);

        // Assert
        Assert.Null(recovered);
    }

    // WHY: An event describes one past change. A later change of the resource must not rewrite the stored original.
    [Fact]
    public async Task Recover_FullCreateAfterALaterPatch_ReturnsTheOriginalOfTheCreation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var created = await host.Resources.CreateAsync(
            s_source,
            ScimIdentityResourceTypes.User,
            UserInput(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"mira","displayName":"Mira"}
                """),
            cancellationToken);

        var id = await host
            .Db
            .Set<ScimSetDelivery>()
            .Where(row => EF.Property<string?>(row, "Agreement") == "combined-1")
            .Select(row => EF.Property<string>(row, "Id"))
            .SingleAsync(cancellationToken);

        var original = await host.OriginalAsync("combined", id, cancellationToken);
        await host.Resources.PatchAsync(
            s_source,
            ScimIdentityResourceTypes.User,
            ResourceId(created.Resource),
            UserPatch(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                "Operations":[{"op":"replace","path":"displayName","value":"Changed"}]}
                """),
            null,
            cancellationToken);

        // Act
        var recovered = await host.Feeds.RecoverAsync(host.Actor, "combined", false, id, cancellationToken);

        // Assert
        Assert.Equal(original, recovered);
        var data = Claims(recovered, host.Key)
            .GetProperty("events")
            .GetProperty(ScimEventUris.CreateFull)
            .GetProperty("data");

        Assert.Equal("Mira", Text(data, "displayName"));
    }

    // WHY: The certificate of the test receiver names only the address 127.0.0.1. With that certificate as a trusted
    // root, the name alone decides. https://www.rfc-editor.org/rfc/rfc8935#section-5.3
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deliver_TrustedCertificateOfAnotherName_FailsTheHandshake(
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        host.Authority.Endpoint = new UriBuilder(host.Authority.Endpoint) { Host = "localhost" }.Uri;

        // Act
        var failure = await Record.ExceptionAsync(() => DeliverOverPrivateRootAsync(host, push, cancellationToken));

        // Assert
        Assert.Equal(
            HttpRequestError.SecureConnectionError,
            Assert.IsType<HttpRequestException>(failure)
                .HttpRequestError);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deliver_TrustedCertificateOfTheReceiver_Delivers(
        bool push
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);

        // Act
        var delivered = await DeliverOverPrivateRootAsync(host, push, cancellationToken);

        // Assert
        Assert.True(delivered);
    }

    private static async Task<bool> DeliverOverPrivateRootAsync(
        SetHost host,
        bool push,
        CancellationToken cancellationToken
    )
    {
        await using var services = host.PrivateRootPublisher();
        await using var scope = services.CreateAsyncScope();
        var transport = scope.ServiceProvider.GetRequiredService<ScimSetTransport>();

        return push
            ? await transport.SendNextAsync(host.Actor, "account", cancellationToken)
            : await transport.CollectAsync(host.Actor, "account", true, cancellationToken) == 1;
    }

    private static ScimSetTransportOptions HoldOptions() => new()
    {
        PollTimeout = TimeSpan.FromMilliseconds(100),
        ReceiverHold = TimeSpan.FromHours(24),
        ReceiverHoldPolicy = "receiver-hold-1",
    };

    private static Task<int> TakeEventTableOfflineAsync(
        SetHost host,
        CancellationToken cancellationToken
    ) => host.Db.Database.ExecuteSqlRawAsync(
        """ALTER TABLE "Set_ScimSecurityEventDeliveries" RENAME TO "Offline" """,
        cancellationToken);

    private static Task<int> BringEventTableOnlineAsync(
        SetHost host,
        CancellationToken cancellationToken
    ) => host.Db.Database.ExecuteSqlRawAsync(
        """ALTER TABLE "Offline" RENAME TO "Set_ScimSecurityEventDeliveries" """,
        cancellationToken);

    /// <summary>Receives and processes one event and releases its original.</summary>
    private static async Task<(string Id, string Original)> ArrangeReleasedOriginalAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        var (id, feed, original) = await ArrangeLocalProcessingAsync(host, 1, cancellationToken);
        Arranged(
            await host
                .Scoped<IScimSetProcessingStore>()
                .ReleaseOriginalAsync(feed, id, "local-rev", "recovery-proof", cancellationToken),
            "the original was released");

        return (id, original);
    }

    /// <summary>Receives two events of one subject.</summary>
    private static async Task<(string First, string Second, ScimSetFeed Feed)> ArrangeOrderedReceiptsAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        var first = await host.PublishAsync("account", "first", "/Users/1", cancellationToken);
        var second = await host.PublishAsync("account", "second", "/Users/1", cancellationToken);
        foreach (var id in (string[])[first, second])
        {
            using var response = await host.PostSetAsync(
                await host.OriginalAsync("account", id, cancellationToken),
                cancellationToken);

            Arranged(response.StatusCode == HttpStatusCode.Accepted, "the event was received");
        }

        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Process, cancellationToken)).Feed;

        return (first, second, feed);
    }

    /// <summary>Applies an event only when the host already applied its predecessor.</summary>
    private static Task<bool> ApplyAfterAsync(
        SetHost host,
        string id,
        string predecessor,
        CancellationToken cancellationToken
    ) => host.Feeds.ProcessAsync(
        host.Actor,
        "account",
        id,
        async (_, token) =>
        {
            host.Db.Applied.Add(new AppliedEvent { Id = id });
            if (!await host.Db.Applied.AnyAsync(row => row.Id == predecessor, token))
            {
                throw new MissingPredecessorException();
            }

            return new ScimSetProcessingProof("local-rev");
        },
        cancellationToken);

    private sealed class MissingPredecessorException : Exception;
}
