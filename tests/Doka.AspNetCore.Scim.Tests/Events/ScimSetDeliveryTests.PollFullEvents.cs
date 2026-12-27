using Microsoft.IdentityModel.JsonWebTokens;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private static readonly string[] s_validMixedSets =
        ["completion-valid", "notice-valid", "patch-valid", "put-valid"];

    [Fact]
    public async Task Collect_MixedSignedBatch_AcknowledgesOnlyTheValidEventsAndReportsTheOthers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var sets = MixedBatch(host);
        var peer = new MixedBatchPeer(sets);
        host.Authority.PollHandler = peer.HandleAsync;
        var invalid = sets
            .Select(set => set.Key)
            .Except(s_validMixedSets)
            .ToArray();

        // Act
        var collected = await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);
        await using var receiver = host.Services.CreateAsyncScope();
        var service = receiver.ServiceProvider.GetRequiredService<ScimSetFeedService>();
        var evidence = new Dictionary<string, ScimSetEvidence?>(StringComparer.Ordinal);
        foreach (var (id, _) in sets)
        {
            evidence[id] = await service.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);
        }

        // Assert
        var receipt = peer.Receipt;
        Assert.Equal(4, collected);
        Assert.Equal(2, peer.Requests);
        Assert.Equal(
            0,
            receipt
                .GetProperty("maxEvents")
                .GetInt32());

        Assert.True(
            receipt
                .GetProperty("returnImmediately")
                .GetBoolean());

        Assert.Equal("en", peer.AcknowledgmentLanguage);
        Assert.Equal(
            s_validMixedSets,
            receipt
                .GetProperty("ack")
                .EnumerateArray()
                .Select(id => id.GetString())
                .Order());

        var errors = receipt.GetProperty("setErrs");
        Assert.Equal(
            7,
            errors
                .EnumerateObject()
                .Count());

        Assert.All(s_validMixedSets, id => Assert.NotNull(evidence[id]));
        Assert.All(
            invalid,
            id =>
            {
                Assert.Equal("invalid_request", Text(errors.GetProperty(id), "err"));
                Assert.False(string.IsNullOrWhiteSpace(Text(errors.GetProperty(id), "description")));
                Assert.Null(evidence[id]);
            });
    }

    [Fact]
    public async Task Collect_ValidEventWhosePredecessorIsMissing_AcknowledgesItAndKeepsItForReconciliation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var attributes = new JsonObject { ["attributes"] = new JsonArray("name.familyName") };
        var peer = new MixedBatchPeer(
            new JsonObject { ["later"] = SignEvent(host, "later", "prov:patch:notice", attributes) });

        host.Authority.PollHandler = peer.HandleAsync;
        var feed = (await host.GrantAsync("account", ScimSetFeedOperation.Process, cancellationToken)).Feed;

        // Act
        await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken);
        var failure = await Record.ExceptionAsync(() => ApplyAfterAsync(host, "later", "earlier", cancellationToken));

        // Assert
        Assert.Equal(
            "later",
            Assert
                .Single(
                    peer
                        .Receipt
                        .GetProperty("ack")
                        .EnumerateArray())
                .GetString());

        Assert.False(peer.Receipt.TryGetProperty("setErrs", out _));
        Assert.IsType<MissingPredecessorException>(failure);
        host.Db.ChangeTracker.Clear();
        Assert.Contains(
            "later",
            await host
                .Scoped<IScimSetProcessingStore>()
                .PendingAsync(feed, 5, cancellationToken));
    }

    [Theory]
    [InlineData("patch-valid")]
    [InlineData("put-valid")]
    [InlineData("notice-valid")]
    [InlineData("completion-valid")]
    public async Task Process_ValidEventOfAMixedSignedBatch_HandsItsClaimsToTheHandler(
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await ArrangeMixedBatchCollectedAsync(host, cancellationToken);
        await using var receiver = host.Services.CreateAsyncScope();
        var service = receiver.ServiceProvider.GetRequiredService<ScimSetFeedService>();
        string? handled = null;

        // Act
        var processed = await service.ProcessAsync(
            host.Actor,
            "account",
            id,
            (claims, _) =>
            {
                handled = Text(claims, "jti");
                return Task.FromResult(new ScimSetProcessingProof("applied"));
            },
            cancellationToken);

        // Assert
        Assert.True(processed);
        Assert.Equal(id, handled);
    }

    [Theory]
    [InlineData("patch-null")]
    [InlineData("patch-unknown")]
    [InlineData("put-schema-null")]
    [InlineData("notice-invalid")]
    [InlineData("completion-invalid")]
    [InlineData("completion-empty")]
    [InlineData("completion-other")]
    public async Task Process_InvalidEventOfAMixedSignedBatch_ReturnsFalseWithoutInvokingTheHandler(
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await ArrangeMixedBatchCollectedAsync(host, cancellationToken);
        await using var receiver = host.Services.CreateAsyncScope();
        var service = receiver.ServiceProvider.GetRequiredService<ScimSetFeedService>();

        // Act
        var processed = await service.ProcessAsync(
            host.Actor,
            "account",
            id,
            (_, _) => throw new InvalidOperationException("Rejected event reached the application."),
            cancellationToken);

        // Assert
        Assert.False(processed);
    }

    private static async Task ArrangeMixedBatchCollectedAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        host.Authority.PollHandler = new MixedBatchPeer(MixedBatch(host)).HandleAsync;
        Arranged(
            await host.Transport.CollectAsync(host.Actor, "account", true, cancellationToken) == 4,
            "four events were collected");
    }

    private static JsonObject MixedBatch(
        SetHost host
    )
    {
        const string patch = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"active","value":true}]}""";

        const string put = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"mira"}""";
        var sets = new JsonObject
        {
            ["patch-null"] =
                SignFull(
                    host,
                    "patch-null",
                    "patch",
                    patch.Replace(
                        """{"op":"replace","path":"active","value":true}""",
                        "null",
                        StringComparison.Ordinal)),
            ["patch-valid"] = SignFull(host, "patch-valid", "patch", patch),
            ["patch-unknown"] =
                SignFull(
                    host,
                    "patch-unknown",
                    "patch",
                    patch.Replace("replace", "move", StringComparison.Ordinal)),
            ["put-schema-null"] =
                SignFull(host, "put-schema-null", "put", """{"schemas":[null],"userName":"mira"}"""),
            ["put-valid"] = SignFull(host, "put-valid", "put", put),
            ["notice-valid"] =
                SignEvent(
                    host,
                    "notice-valid",
                    "prov:patch:notice",
                    new JsonObject { ["attributes"] = new JsonArray("name.familyName") }),
            ["notice-invalid"] = SignEvent(
                host,
                "notice-invalid",
                "prov:patch:notice",
                new JsonObject { ["attributes"] = new JsonArray("name..familyName") }),
        };

        AddMixedCompletions(sets, host);

        return sets;
    }

    /// <summary>
    /// Adds the asynchronous completions of the mixed batch: valid, invalid, empty and of another resource.
    /// </summary>
    private static void AddMixedCompletions(
        JsonObject sets,
        SetHost host
    )
    {
        sets["completion-valid"] = SignEvent(
            host,
            "completion-valid",
            "misc:asyncresp",
            new JsonObject
            {
                ["method"] = "PUT",
                ["status"] = "200",
                ["location"] = "/Users/1",
            });

        sets["completion-invalid"] = SignEvent(
            host,
            "completion-invalid",
            "misc:asyncresp",
            new JsonObject
            {
                ["method"] = "PUT",
                ["status"] = "200",
                ["location"] = 42,
            });

        sets["completion-empty"] = SignEvent(
            host,
            "completion-empty",
            "misc:asyncresp",
            new JsonObject
            {
                ["method"] = "PUT",
                ["status"] = "200",
                ["response"] = new JsonObject(),
            });

        sets["completion-other"] = SignEvent(
            host,
            "completion-other",
            "misc:asyncresp",
            new JsonObject
            {
                ["method"] = "PUT",
                ["status"] = "200",
                ["response"] = new JsonObject
                {
                    ["id"] = "2",
                    ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                },
            });
    }

    private static string SignFull(
        SetHost host,
        string id,
        string operation,
        string data
    ) => SignEvent(host, id, "prov:" + operation + ":full", new JsonObject { ["data"] = JsonNode.Parse(data) });

    private static string SignEvent(
        SetHost host,
        string id,
        string eventName,
        JsonObject payload
    )
    {
        var claims = new JsonObject
        {
            ["txn"] = "source-operation-" + id,
            ["iss"] = "issuer",
            ["aud"] = "audience",
            ["jti"] = id,
            ["iat"] = host
                .Clock
                .GetUtcNow()
                .ToUnixTimeSeconds(),
            ["sub_id"] = new JsonObject
            {
                ["format"] = "scim",
                ["uri"] = "/Users/1",
                ["id"] = "1",
            },
            ["events"] = new JsonObject
            {
                ["urn:ietf:params:scim:event:" + eventName] = payload,
            },
        };

        return new JsonWebTokenHandler().CreateToken(
            claims.ToJsonString(),
            host.Signing,
            new Dictionary<string, object> { ["typ"] = "secevent+jwt" });
    }

    private sealed class MixedBatchPeer
    {
        private readonly JsonObject _sets;
        private int _requests;

        public MixedBatchPeer(
            JsonObject sets
        )
        {
            _sets = sets;
        }

        internal int Requests => Volatile.Read(ref _requests);
        internal string? AcknowledgmentLanguage { get; private set; }
        internal JsonElement Receipt { get; private set; }

        internal async Task HandleAsync(
            HttpContext http
        )
        {
            var first = Interlocked.Increment(ref _requests) == 1;
            if (!first)
            {
                AcknowledgmentLanguage = http.Request.Headers.ContentLanguage.ToString();
                using var ack = await JsonDocument.ParseAsync(
                    http.Request.Body,
                    cancellationToken: http.RequestAborted);

                Receipt = ack.RootElement.Clone();
            }

            http.Response.ContentType = "application/json";
            await JsonSerializer.SerializeAsync(
                http.Response.Body,
                new JsonObject
                {
                    ["sets"] = first
                        ? _sets
                        : new JsonObject(),
                },
                cancellationToken: http.RequestAborted);
        }
    }
}
