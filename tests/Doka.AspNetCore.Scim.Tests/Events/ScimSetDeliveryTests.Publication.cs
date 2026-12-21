using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private const string FullCreate = "urn:ietf:params:scim:event:prov:create:full";
    private const string PatchNotice = "urn:ietf:params:scim:event:prov:patch:notice";

    private const string StrictPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
        {"op":"replace","path":"title","value":"rejected"}]}
        """;

    [Fact]
    public async Task Create_AttributeWithheldFromTheRecipient_ReturnsItToTheWriter()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeWithheldDisclosure(host);

        // Act
        var created = await CreateWithPrivateNickNameAsync(host, cancellationToken);

        // Assert
        Assert.Equal("recipient-private", Text(created.Resource, "nickName"));
    }

    [Fact]
    public async Task Patch_AttributeWithheldFromSubscribers_ReturnsItToTheWriter()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeWithheldDisclosure(host);
        var created = await CreateWithPrivateNickNameAsync(host, cancellationToken);

        // Act
        var result = await PatchPrivateTitleAsync(host, ResourceId(created.Resource), cancellationToken);

        // Assert
        Assert.Equal("private title", Text(result.Resource, "title"));
    }

    [Fact]
    public async Task Patch_AttributeWithheldFromSubscribers_PublishesSafeFullCreateAndWholeNoticeOnTheCombinedFeed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, _, _) = await ArrangeWithheldPatchAsync(host, 2, cancellationToken);
        var both = await host.GrantAsync("combined", ScimSetFeedOperation.Poll, cancellationToken);

        // Act
        var page = await host.Sets.DeliverAsync(both.Feed, 5, IScimSetStore.DefaultMaximumBytes, cancellationToken);
        var delivered = new List<(string Id, JsonElement Claims)>();
        foreach (var item in page.Items)
        {
            var original = await host.OriginalAsync("combined", item.Id, cancellationToken);
            delivered.Add((item.Id, await ClaimsAsync(original, both.VerificationKey)));
        }

        // Assert
        Assert.Equal(2, page.Items.Count);
        var transactions = new HashSet<string>(StringComparer.Ordinal);
        var deliveredEvents = new HashSet<string>(StringComparer.Ordinal);
        Assert.All(
            delivered,
            entry =>
            {
                var claims = entry.Claims;
                Assert.Equal(entry.Id, Text(claims, "jti"));
                Assert.Equal("issuer", Text(claims, "iss"));
                Assert.Equal("audience", Text(claims, "aud"));
                Assert.Equal(
                    JsonValueKind.Number,
                    claims.GetProperty("iat")
                        .ValueKind);

                Assert.True(transactions.Add(Assert.IsType<string>(Text(claims, "txn"))));
                Assert.False(claims.TryGetProperty("sub", out _));
                var subject = claims.GetProperty("sub_id");
                Assert.Equal("scim", Text(subject, "format"));
                Assert.Equal("/Users/" + id, Text(subject, "uri"));
                Assert.Equal(id, Text(subject, "id"));
                Assert.False(subject.TryGetProperty("externalId", out _));
                Assert.DoesNotContain("private title", claims.GetRawText(), StringComparison.Ordinal);
                Assert.True(
                    deliveredEvents.Add(
                        Assert.Single(
                                claims
                                    .GetProperty("events")
                                    .EnumerateObject())
                            .Name));
            });

        var events = delivered
            .Select(entry => entry.Claims.GetProperty("events"))
            .ToArray();

        var full = Assert
            .Single(events, item => item.TryGetProperty(FullCreate, out _))
            .GetProperty(FullCreate);

        Assert.False(full.TryGetProperty("attributes", out _));
        var data = full.GetProperty("data");
        Assert.Equal("alice", Text(data, "userName"));
        Assert.False(data.TryGetProperty("nickName", out _));
        Assert.False(data.TryGetProperty("title", out _));
        var notice = Assert
            .Single(events, item => item.TryGetProperty(PatchNotice, out _))
            .GetProperty(PatchNotice);

        Assert.Contains(
            notice
                .GetProperty("attributes")
                .EnumerateArray(),
            attr => attr.ValueEquals("title"));

        Assert.False(notice.TryGetProperty("data", out _));
    }

    [Fact]
    public async Task Patch_AttributeWithheldFromSubscribers_BlocksTheFullOnlyFeedAsUnrepresentable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, result, _) = await ArrangeWithheldPatchAsync(host, 3, cancellationToken);
        var fullFeed = await host.GrantAsync("full-only", ScimSetFeedOperation.Poll, cancellationToken);

        // Act
        var blocks = await host.Sets.BlocksAsync(fullFeed.Feed, 5, null, cancellationToken);
        var delivered = await host.Sets.DeliverAsync(
            fullFeed.Feed,
            5,
            IScimSetStore.DefaultMaximumBytes,
            cancellationToken);

        // Assert
        var block = Assert.Single(blocks);
        Assert.Equal(result.Revision, block.Revision);
        Assert.Equal("unrepresentable", block.Reason);
        Assert.Single(delivered.Items);
    }

    [Fact]
    public async Task Patch_StrictFullFeedCannotRepresentTheChange_ThrowsAndKeepsTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var type = ScimIdentityResourceTypes.User;
        var (id, result, _) = await ArrangeWithheldPatchAsync(host, 4, cancellationToken);
        var fullFeed = await host.GrantAsync("full-only", ScimSetFeedOperation.Poll, cancellationToken);
        host.Authority.Strict = true;
        var next = UserPatch(StrictPatch);

        // Act
        var error = await Record.ExceptionAsync(() => host.Resources.PatchAsync(
            s_source,
            type,
            id,
            next,
            null,
            cancellationToken));

        var after = await host.Resources.GetAsync(s_source, type, id, cancellationToken);
        var blocks = await host.Sets.BlocksAsync(fullFeed.Feed, 5, null, cancellationToken);

        // Assert
        Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(
            result.Revision,
            Assert.IsType<ScimResourceSnapshot>(after, exactMatch: false)
                .Revision);

        Assert.Equal("private title", Text(after.Resource, "title"));
        Assert.Single(blocks);
    }

    [Fact]
    public async Task Resume_AutomaticPassOverACorrectionRequiringManualRelease_ResumesNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, _, block) = await ArrangeWithheldPatchAsync(host, 5, cancellationToken);
        host.Clock.Advance(TimeSpan.FromHours(2));
        host.Authority.Correction = Arranged(block)
            .Transaction;

        var recovery = host.Scoped<ScimPublicationRecovery>();

        // Act
        var resumed = await recovery.ResumeAsync(host.Actor, "full-only", false, cancellationToken);

        // Assert
        Assert.Equal(0, resumed);
    }

    [Fact]
    public async Task Resume_AutomaticPassOverAnAutomaticCorrection_PublishesTheHistoricalNoticeOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, _, block) = await ArrangeWithheldPatchAsync(host, 5, cancellationToken);
        host.Clock.Advance(TimeSpan.FromHours(2));
        host.Authority.Correction = Arranged(block)
            .Transaction;

        host.Authority.CorrectionRequiresManualRelease = false;
        var recovery = host.Scoped<ScimPublicationRecovery>();

        // Act
        var first = await recovery.ResumeAsync(host.Actor, "full-only", false, cancellationToken);
        var second = await recovery.ResumeAsync(host.Actor, "full-only", false, cancellationToken);

        // Assert
        Assert.Equal(1, first);
        Assert.Equal(0, second);
    }

    [Fact]
    public async Task Resume_ManualPassWithAnAuthorizedCorrection_PublishesTheHistoricalNoticeOnce()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (_, _, arranged) = await ArrangeWithheldPatchAsync(host, 6, cancellationToken);
        var block = Arranged(arranged);
        var fullFeed = await host.GrantAsync("full-only", ScimSetFeedOperation.Poll, cancellationToken);
        var recovery = host.Scoped<ScimPublicationRecovery>();

        // Act
        var first = await recovery.ResumeAsync(host.Actor, "full-only", true, cancellationToken);
        var second = await recovery.ResumeAsync(host.Actor, "full-only", true, cancellationToken);
        var blocks = await host.Sets.BlocksAsync(fullFeed.Feed, 5, null, cancellationToken);
        var resumes = await host.Sets.DeliverAsync(
            fullFeed.Feed,
            5,
            IScimSetStore.DefaultMaximumBytes,
            cancellationToken);

        List<JsonElement> historical = [];
        foreach (var original in resumes.Items)
        {
            var bytes = await host.OriginalAsync("full-only", original.Id, cancellationToken);
            var claims = await ClaimsAsync(bytes, fullFeed.VerificationKey);
            if (claims
                .GetProperty("events")
                .TryGetProperty("urn:ietf:params:scim:event:prov:patch:notice", out _))
            {
                historical.Add(claims);
            }
        }

        // Assert
        Assert.Equal(1, first);
        Assert.Equal(0, second);
        Assert.Empty(blocks);
        Assert.Equal(2, resumes.Items.Count);
        var eventSeconds = (block.Occurred.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks)
            / (decimal)TimeSpan.TicksPerSecond;

        var noticeClaims = Assert.Single(historical);
        Assert.Equal(block.Transaction, Text(noticeClaims, "txn"));
        Assert.Equal(
            eventSeconds,
            noticeClaims
                .GetProperty("toe")
                .GetDecimal());

        Assert.True(
            noticeClaims
                .GetProperty("iat")
                .GetDecimal()
            >= eventSeconds + 7200m);

        Assert.Equal(
            "displayName",
            Assert
                .Single(
                    noticeClaims
                        .GetProperty("events")
                        .GetProperty("urn:ietf:params:scim:event:prov:patch:notice")
                        .GetProperty("attributes")
                        .EnumerateArray())
                .GetString());
    }

    private static void ArrangeWithheldDisclosure(
        SetHost host
    )
    {
        host.Authority.CombinedSubjects = new ScimSetEventPolicy
        {
            SelectOutboundIdentifiers = uri => new JsonObject
            {
                ["id"] = uri
                    .Split('/')[^1],
                ["externalId"] = "withheld",
            },
        };

        host.Authority.RecipientRead = (_, field) => field is not ("nickName" or "externalId");
    }

    private static Task<ScimResourceSnapshot> CreateWithPrivateNickNameAsync(
        SetHost host,
        CancellationToken cancellationToken
    ) => host.Resources.CreateAsync(
        s_source,
        ScimIdentityResourceTypes.User,
        UserInput(
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","title":"initial",
            "nickName":"recipient-private"}
            """),
        cancellationToken);

    private static Task<ScimResourceSnapshot> PatchPrivateTitleAsync(
        SetHost host,
        string id,
        CancellationToken cancellationToken
    ) => host.Resources.PatchAsync(
        s_source,
        ScimIdentityResourceTypes.User,
        id,
        UserPatch(
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"replace","path":"displayName","value":"Visible"},
            {"op":"replace","path":"title","value":"private title"}]}
            """),
        null,
        cancellationToken);

    private static async Task<(string Id, ScimResourceSnapshot Result, ScimPublicationBlock? Block)>
        ArrangeWithheldPatchAsync(
            SetHost host,
            int steps,
            CancellationToken cancellationToken
        )
    {
        ArrangeWithheldDisclosure(host);
        var created = await CreateWithPrivateNickNameAsync(host, cancellationToken);
        var id = ResourceId(created.Resource);
        var result = await PatchPrivateTitleAsync(host, id, cancellationToken);
        if (steps < 3)
        {
            return (id, result, null);
        }

        var both = await host.GrantAsync("combined", ScimSetFeedOperation.Poll, cancellationToken);
        await host.Sets.DeliverAsync(both.Feed, 5, IScimSetStore.DefaultMaximumBytes, cancellationToken);
        if (steps < 4)
        {
            return (id, result, null);
        }

        var fullFeed = await host.GrantAsync("full-only", ScimSetFeedOperation.Poll, cancellationToken);
        var block = (await host.Sets.BlocksAsync(fullFeed.Feed, 5, null, cancellationToken)).Single();
        await host.Sets.DeliverAsync(fullFeed.Feed, 5, IScimSetStore.DefaultMaximumBytes, cancellationToken);
        if (steps < 5)
        {
            return (id, result, block);
        }

        host.Authority.Strict = true;
        await ArrangeFailureAsync<ScimProtocolException>(() => host.Resources.PatchAsync(
            s_source,
            ScimIdentityResourceTypes.User,
            id,
            UserPatch(StrictPatch),
            null,
            cancellationToken));

        if (steps < 6)
        {
            return (id, result, block);
        }

        host.Clock.Advance(TimeSpan.FromHours(2));
        host.Authority.Correction = block.Transaction;
        var automatic = await host
            .Scoped<ScimPublicationRecovery>()
            .ResumeAsync(host.Actor, "full-only", false, cancellationToken);

        Arranged(automatic == 0, "the automatic pass resumes nothing");

        return (id, result, block);
    }
}
