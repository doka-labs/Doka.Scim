using Doka.Scim.Protocol.Patch;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_EntraRemovalNamingDuplicateAndAbsentMembers_LeavesTheUnnamedMember(
        bool restrictRemovedMember
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (memberIds, group) = await ArrangeTeamAsync(host, restrictRemovedMember, cancellationToken);

        // Act
        var result = await RemoveTeamMembersAsync(host, ResourceId(group.Resource), memberIds, cancellationToken);

        // Assert
        Assert.Equal(
            memberIds[2],
            Text(
                Assert.Single(
                    result
                        .Resource
                        .GetProperty("members")
                        .EnumerateArray()),
                "value"));
    }

    [Theory]
    [InlineData("full-only")]
    [InlineData("combined")]
    public async Task Patch_EntraRemovalOfMembersTheRecipientKnows_PublishesTheWholeRemovalAsFullPatch(
        string feedId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var type = ScimIdentityResourceTypes.Group;
        var (memberIds, group) = await ArrangeTeamAsync(host, false, cancellationToken);

        // Act
        await RemoveTeamMembersAsync(host, ResourceId(group.Resource), memberIds, cancellationToken);
        var (blocks, events) = await ReadPublishedEventsAsync(host, feedId, cancellationToken);

        // Assert
        Assert.Empty(blocks);
        var published = Assert.Single(
            events,
            entry => Assert
                .Single(entry.EnumerateObject())
                .Name
                .Contains(":patch:", StringComparison.Ordinal));

        var data = published
            .GetProperty("urn:ietf:params:scim:event:prov:patch:full")
            .GetProperty("data");

        Assert.DoesNotContain("absent-synthetic-id", data.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(memberIds[2], data.GetRawText(), StringComparison.Ordinal);
        var operations = ScimPatchParser.ParseElement(data, type);
        Assert.All(operations, op => Assert.Equal(ScimPatchAction.Remove, op.Action));
        var replay = ScimPatchApplicator.Apply(group.Resource, type, operations, new ScimFilterEvaluator());
        Assert.Equal(
            memberIds[2],
            Text(
                Assert.Single(
                    replay
                        .Resource
                        .GetProperty("members")
                        .EnumerateArray()),
                "value"));
    }

    [Fact]
    public async Task Patch_EntraRemovalOfAMemberTheRecipientDoesNotKnow_BlocksTheFullOnlyFeed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (memberIds, group) = await ArrangeTeamAsync(host, true, cancellationToken);

        // Act
        var result = await RemoveTeamMembersAsync(host, ResourceId(group.Resource), memberIds, cancellationToken);
        var (blocks, events) = await ReadPublishedEventsAsync(host, "full-only", cancellationToken);

        // Assert
        Assert.Equal(
            result.Revision,
            Assert.Single(blocks)
                .Revision);

        Assert.DoesNotContain(
            events,
            entry => Assert
                .Single(entry.EnumerateObject())
                .Name
                .Contains(":patch:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Patch_EntraRemovalOfAMemberTheRecipientDoesNotKnow_PublishesANoticeOnTheCombinedFeed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (memberIds, group) = await ArrangeTeamAsync(host, true, cancellationToken);

        // Act
        await RemoveTeamMembersAsync(host, ResourceId(group.Resource), memberIds, cancellationToken);
        var (blocks, events) = await ReadPublishedEventsAsync(host, "combined", cancellationToken);

        // Assert
        Assert.Empty(blocks);
        var published = Assert.Single(
            events,
            entry => Assert
                .Single(entry.EnumerateObject())
                .Name
                .Contains(":patch:", StringComparison.Ordinal));

        var notice = published.GetProperty("urn:ietf:params:scim:event:prov:patch:notice");
        Assert.Contains(
            notice
                .GetProperty("attributes")
                .EnumerateArray(),
            path => path.ValueEquals("members"));

        Assert.False(notice.TryGetProperty("data", out _));
        Assert.DoesNotContain(memberIds[1], published.GetRawText(), StringComparison.Ordinal);
    }

    private static async Task<(List<string> MemberIds, ScimResourceSnapshot Group)> ArrangeTeamAsync(
        SetHost host,
        bool restrictRemovedMember,
        CancellationToken cancellationToken
    )
    {
        var type = ScimIdentityResourceTypes.Group;
        List<string> memberIds = [];
        foreach (var name in new[] { "alice", "bob", "carol" })
        {
            var user = ScimIdentityResourceTypes.User;
            var input = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { user.BaseSchema.Id },
                    userName = name,
                });

            var created = await host.Resources.CreateAsync(
                s_source,
                user,
                ScimResourceInputValidator.Parse(input, user),
                cancellationToken);

            memberIds.Add(ResourceId(created.Resource));
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                displayName = "team",
                members = memberIds
                    .Select(id => new { value = id })
                    .ToArray(),
            });

        var group = await host.Resources.CreateAsync(
            s_source,
            type,
            ScimResourceInputValidator.Parse(body, type),
            cancellationToken);

        host.Authority.RelatedMembers = restrictRemovedMember
            ? [memberIds[0], memberIds[2]]
            : [memberIds[0], memberIds[1]];

        return (memberIds, group);
    }

    private static Task<ScimResourceSnapshot> RemoveTeamMembersAsync(
        SetHost host,
        string groupId,
        List<string> memberIds,
        CancellationToken cancellationToken
    )
    {
        var type = ScimIdentityResourceTypes.Group;
        var request = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "Remove",
                        path = "members",
                        value = new[]
                        {
                            new { value = memberIds[0] },
                            new { value = memberIds[1] },
                            new { value = "absent-synthetic-id" },
                            new { value = memberIds[1] },
                        },
                    },
                },
            });

        return host.Resources.PatchAsync(
            s_source,
            type,
            groupId,
            ScimPatchParser.Parse(request, type, ScimCompatibilityProfile.Entra),
            null,
            cancellationToken);
    }

    private static async Task<(IReadOnlyList<ScimPublicationBlock> Blocks, List<JsonElement> Events)>
        ReadPublishedEventsAsync(
            SetHost host,
            string feedId,
            CancellationToken cancellationToken
        )
    {
        var feed = await host.GrantAsync(feedId, ScimSetFeedOperation.Poll, cancellationToken);
        var blocks = await host.Sets.BlocksAsync(feed.Feed, 10, null, cancellationToken);
        List<JsonElement> events = [];
        foreach (var item in (await host.Sets.DeliverAsync(
            feed.Feed,
            10,
            IScimSetStore.DefaultMaximumBytes,
            cancellationToken)).Items)
        {
            var original = await host.OriginalAsync(feedId, item.Id, cancellationToken);
            var claims = await ClaimsAsync(original, feed.VerificationKey);
            events.Add(claims.GetProperty("events"));
        }

        return (blocks, events);
    }
}
