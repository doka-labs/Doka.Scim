using Doka.Scim.Protocol.Patch;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task Patch_MemberWithoutReferenceUnderAStrictFullFeed_IsStoredAndPublishedAsFull()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var type = ScimIdentityResourceTypes.Group;
        var (memberIds, group) = await ArrangeTeamAsync(host, false, cancellationToken);
        await RemoveTeamMembersAsync(host, ResourceId(group.Resource), memberIds, cancellationToken);
        host.Authority.RelatedMembers = null;
        host.Authority.Strict = true;
        var patch = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = new[]
                {
                    new
                    {
                        op = "add",
                        path = "members",
                        value = new[] { new { value = memberIds[0] } },
                    },
                },
            });

        // Act
        var changed = await host.Resources.PatchAsync(
            s_source,
            type,
            ResourceId(group.Resource),
            ScimPatchParser.Parse(patch, type),
            null,
            cancellationToken);

        var (blocks, events) = await ReadPublishedEventsAsync(host, "full-only", cancellationToken);

        // Assert
        Assert.Equal(
            2,
            changed
                .Resource
                .GetProperty("members")
                .GetArrayLength());

        Assert.Empty(blocks);
        Assert.Contains(
            events,
            entry => entry.TryGetProperty("urn:ietf:params:scim:event:prov:patch:full", out var full)
                && full
                    .GetRawText()
                    .Contains("\"add\"", StringComparison.Ordinal));
    }
}
