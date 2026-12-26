using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string CommittedDisplayPatch =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"displayName","value":"committed"}]}""";

    private static readonly ScimLogicalWriteIdentity s_asyncLogicalWrite = new(
        "async-client-operation",
        "machine-1",
        "epoch-1");

    [Fact]
    public async Task PatchUser_ConfirmedWriteReplayedConcurrentlyOnTwoHosts_ReturnsTheCommittedValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var confirmed = await ConfirmWriteOnTwoHostsAsync(cancellationToken);

        // Act
        var responses = await ReplayConfirmedWriteConcurrentlyAsync(confirmed, cancellationToken);

        // Assert
        Assert.All(
            responses,
            response =>
            {
                Assert.Equal(HttpStatusCode.OK, response.Status);
                Assert.Equal(confirmed.Committed, response.Tag);
            });
    }

    [Fact]
    public async Task PatchUser_ConfirmedWriteReplayedConcurrentlyOnTwoHosts_LeavesJournalOutboxAndMappingsAtOneChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var confirmed = await ConfirmWriteOnTwoHostsAsync(cancellationToken);

        // Act
        await ReplayConfirmedWriteConcurrentlyAsync(confirmed, cancellationToken);

        // Assert
        await using var di = App.Services.CreateAsyncScope();
        var db = di.ServiceProvider.GetRequiredService<Host>();
        Assert.Equal(
            2,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            2,
            await db
                .Set<ScimDeliveryMessage>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            2,
            await db.DuplicateEffects.CountAsync(effect => effect.Context == nameof(Host), cancellationToken));

        Assert.Equal(
            2,
            await db.DuplicateEffects.CountAsync(
                effect => effect.Context == nameof(SharedProjection),
                cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAsyncResult_ConfirmedPatch_CompletesWith200ForItsOriginalTransaction(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, original) = await CreateConfirmedWriteTargetAsync(cancellationToken);

        // Act
        var completion = await PatchConfirmedAsync(target, original, bulk, cancellationToken);

        // Assert
        Assert.Equal("200", completion.Status);
        Assert.Equal(completion.Expected, completion.Transaction);
    }

    // WHY: Replay contract: the same logical write accepted again after a host restart completes with 200 against the
    // stale validator, because the first run already committed it; only that first run changes the user.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAsyncResult_ConfirmedPatchRepeatedAfterARestart_CompletesWith200WithoutASecondChange(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, original) = await CreateConfirmedWriteTargetAsync(cancellationToken);

        // Act
        var first = await PatchConfirmedAsync(target, original, bulk, cancellationToken);
        await RestartAsync(cancellationToken);
        var repeated = await PatchConfirmedAsync(target, original, bulk, cancellationToken);

        // Assert
        Assert.Equal("200", first.Status);
        Assert.Equal("200", repeated.Status);
        Assert.Equal(repeated.Expected, repeated.Transaction);
        await using var scope = App.Services.CreateAsyncScope();
        Assert.Equal(
            2,
            await scope
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAsyncResult_ConfirmedPatchFromAnotherClientIncarnation_CompletesWith412(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, original) = await CreateConfirmedWriteTargetAsync(cancellationToken);
        RequireOutcome("200", (await PatchConfirmedAsync(target, original, bulk, cancellationToken)).Status);
        await RestartAsync(cancellationToken);
        RequireOutcome("200", (await PatchConfirmedAsync(target, original, bulk, cancellationToken)).Status);
        _authority.LogicalWrite = s_asyncLogicalWrite with { ClientIncarnation = "other" };

        // Act
        var other = await PatchConfirmedAsync(target, original, bulk, cancellationToken);

        // Assert
        Assert.Equal("412", other.Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetAsyncResult_ConfirmedPatchRepeatedUnderStrictWritePreconditions_CompletesWith412(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, original) = await CreateConfirmedWriteTargetAsync(cancellationToken);
        RequireOutcome("200", (await PatchConfirmedAsync(target, original, bulk, cancellationToken)).Status);
        _authority.StrictWritePreconditions = true;

        // Act
        var repeated = await PatchConfirmedAsync(target, original, bulk, cancellationToken);

        // Assert
        Assert.Equal("412", repeated.Status);
    }

    private async Task<ConfirmedWrite> ConfirmWriteOnTwoHostsAsync(
        CancellationToken cancellationToken
    )
    {
        _authority.QualifyDuplicates = true;
        await RestartAsync(cancellationToken);
        var firstClient = await StartSecondHostAsync(cancellationToken);
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"concurrent-confirm"}
            """,
            cancellationToken);

        var target = "Users/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();

        using var read = await SendAsync(HttpMethod.Get, target, cancellationToken);
        var original = Assert
            .IsType<EntityTagHeaderValue>(read.Headers.ETag, exactMatch: false)
            .ToString();

        _authority.LogicalWrite = new ScimLogicalWriteIdentity("two-host-operation", "client", "epoch");
        using var first = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(CommittedDisplayPatch) { Condition = original },
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, first.StatusCode);

        return new ConfirmedWrite(target, original, firstClient, first.Headers.ETag);
    }

    private async Task<ReplayResponse[]> ReplayConfirmedWriteConcurrentlyAsync(
        ConfirmedWrite confirmed,
        CancellationToken cancellationToken
    )
    {
        var responses = await Task.WhenAll(
            SendAsync(
                HttpMethod.Patch,
                confirmed.Target,
                new AsyncSend(CommittedDisplayPatch)
                {
                    Condition = confirmed.Original,
                    Client = confirmed.FirstClient,
                },
                cancellationToken),
            SendAsync(
                HttpMethod.Patch,
                confirmed.Target,
                new AsyncSend(CommittedDisplayPatch) { Condition = confirmed.Original },
                cancellationToken));

        return responses
            .Select(response =>
            {
                using (response)
                {
                    return new ReplayResponse(response.StatusCode, response.Headers.ETag);
                }
            })

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private async Task<(string Target, string Original)> CreateConfirmedWriteTargetAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"async-confirm"}
            """,
            cancellationToken);

        var target = "Users/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();

        using var read = await SendAsync(HttpMethod.Get, target, cancellationToken);
        _authority.LogicalWrite = s_asyncLogicalWrite;
        _authority.CanRun = true;

        return (target, Assert
            .IsType<EntityTagHeaderValue>(read.Headers.ETag, exactMatch: false)
            .ToString());
    }

    /// <summary>
    /// Sends the confirmed display-name patch deferred, directly or as a one-part bulk, and returns the transaction the
    /// completion should name, the transaction it does name, and its status.
    /// </summary>
    private async Task<ConfirmedCompletion> PatchConfirmedAsync(
        string target,
        string original,
        bool bulk,
        CancellationToken cancellationToken
    )
    {
        using var document = JsonDocument.Parse(CommittedDisplayPatch);
        using var pending = bulk
            ? await SendAsync(
                HttpMethod.Post,
                "Bulk",
                new AsyncSend(
                    JsonSerializer.Serialize(
                        new
                        {
                            schemas = s_bulkSchema,
                            Operations = new[]
                            {
                                new
                                {
                                    method = "PATCH",
                                    path = "/" + target,
                                    version = original,
                                    data = document.RootElement,
                                },
                            },
                        })) { Async = true },
                cancellationToken)
            : await SendAsync(
                HttpMethod.Patch,
                target,
                new AsyncSend(CommittedDisplayPatch)
                {
                    Async = true,
                    Condition = original,
                },
                cancellationToken);

        var transaction = pending
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var token = await ResultAsync(
            "AsyncResults/"
            + transaction
            + (bulk
                ? "/0"
                : string.Empty),
            cancellationToken);

        var claims = ScimSetCodec.Verify(token, Authority.Issuer, Authority.Audience, _authority.Key);

        return new ConfirmedCompletion(
            bulk
                ? ScimSecurityEvents.BulkTransaction(transaction, 0)
                : transaction,
            claims
                .GetProperty("txn")
                .GetString(),
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());
    }

    private sealed record ConfirmedWrite(
        string Target,
        string Original,
        HttpClient FirstClient,
        EntityTagHeaderValue? Committed
    );

    private sealed record ReplayResponse(
        HttpStatusCode Status,
        EntityTagHeaderValue? Tag
    );

    private sealed record ConfirmedCompletion(
        string Expected,
        string? Transaction,
        string? Status
    );
}
