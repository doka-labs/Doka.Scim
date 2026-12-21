using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Patch;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Fact]
    public async Task Blocks_MoreDeniedObligationsThanOnePage_ContinuesAfterTheLastBlockOfThePage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await ArrangeDeniedPatchesAsync(host, cancellationToken);
        var feed = await host.GrantAsync("full-only", ScimSetFeedOperation.Recover, cancellationToken);

        // Act
        var first = await host.Sets.BlocksAsync(feed.Feed, 128, null, cancellationToken);
        var rest = await host.Sets.BlocksAsync(feed.Feed, 128, first[^1], cancellationToken);

        // Assert
        Assert.Equal(128, first.Count);
        Assert.Single(rest);
    }

    [Fact]
    public async Task Resume_CorrectionForTheLastDeniedObligation_ReleasesOnlyThatObligation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await ArrangeDeniedPatchesAsync(host, cancellationToken);
        var feed = await host.GrantAsync("full-only", ScimSetFeedOperation.Recover, cancellationToken);
        var first = await host.Sets.BlocksAsync(feed.Feed, 128, null, cancellationToken);
        var last = (await host.Sets.BlocksAsync(feed.Feed, 128, first[^1], cancellationToken)).Single();
        host.Authority.Correction = last.Transaction;

        // Act
        var resumed = await host
            .Scoped<ScimPublicationRecovery>()
            .ResumeAsync(host.Actor, "full-only", true, cancellationToken);

        var tail = await host.Sets.BlocksAsync(feed.Feed, 128, first[^1], cancellationToken);
        var head = await host.Sets.BlocksAsync(feed.Feed, 128, null, cancellationToken);

        // Assert
        Assert.Equal(1, resumed);
        Assert.Empty(tail);
        Assert.Equal(128, head.Count);
    }

    [Fact]
    public async Task Patch_ManyVisibleOperationsAfterAReplace_PublishesTheEffectivePutAndTheOrderedOperations()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var replaced = await ArrangeManyOperationsAfterAReplaceAsync(host, cancellationToken);

        // Act
        await host.Resources.PatchAsync(
            s_source,
            ScimIdentityResourceTypes.User,
            replaced.Id,
            replaced.Patch,
            null,
            cancellationToken);

        // Assert
        var page = await host.Sets.DeliverAsync(
            replaced.FullOnly.Feed,
            5,
            IScimSetStore.DefaultMaximumBytes,
            cancellationToken);

        Assert.Equal(3, page.Items.Count);
        var actions = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var item in page.Items)
        {
            var original = await host.OriginalAsync("full-only", item.Id, cancellationToken);
            var claims = await ClaimsAsync(original, replaced.FullOnly.VerificationKey, replaced.FullOnly.EventPolicy);
            var action = Assert.Single(
                claims
                    .GetProperty("events")
                    .EnumerateObject());

            actions.Add(action.Name, action.Value.GetProperty("data"));
        }

        Assert.Equal("second", Text(actions["urn:ietf:params:scim:event:prov:put:full"], "displayName"));
        Assert.Equal(
            replaced.Values,
            actions["urn:ietf:params:scim:event:prov:patch:full"]
                .GetProperty("Operations")
                .EnumerateArray()
                .Select(operation => Text(operation, "value")));
    }

    [Fact]
    public async Task Patch_ManyVisibleOperationsAfterAReplace_BlocksNoEventOfTheFullFeed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var replaced = await ArrangeManyOperationsAfterAReplaceAsync(host, cancellationToken);

        // Act
        await host.Resources.PatchAsync(
            s_source,
            ScimIdentityResourceTypes.User,
            replaced.Id,
            replaced.Patch,
            null,
            cancellationToken);

        // Assert
        Assert.Empty(await host.Sets.BlocksAsync(replaced.FullOnly.Feed, 5, null, cancellationToken));
    }

    [Fact]
    public async Task Patch_ManyVisibleOperationsAfterAReplace_PublishesOneNoticeOnTheCombinedFeed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var replaced = await ArrangeManyOperationsAfterAReplaceAsync(host, cancellationToken);

        // Act
        await host.Resources.PatchAsync(
            s_source,
            ScimIdentityResourceTypes.User,
            replaced.Id,
            replaced.Patch,
            null,
            cancellationToken);

        // Assert
        var page = await host.Sets.DeliverAsync(
            replaced.Combined.Feed,
            5,
            IScimSetStore.DefaultMaximumBytes,
            cancellationToken);

        var notices = 0;
        foreach (var item in page.Items)
        {
            var original = await host.OriginalAsync("combined", item.Id, cancellationToken);
            var claims = await ClaimsAsync(original, replaced.Combined.VerificationKey);
            if (claims
                .GetProperty("events")
                .TryGetProperty("urn:ietf:params:scim:event:prov:patch:notice", out _))
            {
                notices++;
            }
        }

        Assert.Equal(1, notices);
    }

    /// <summary>
    /// Creates a user, replaces its display name and prepares a patch of 101 visible display name replacements,
    /// with a full-only and a combined poll feed granted before the patch.
    /// </summary>
    private static async Task<ManyOperations> ArrangeManyOperationsAfterAReplaceAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        var type = ScimIdentityResourceTypes.User;
        var created = await host.Resources.CreateAsync(
            s_source,
            type,
            UserInput(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","displayName":"first"}
                """),
            cancellationToken);

        var id = ResourceId(created.Resource);
        var update = UserInput(
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","displayName":"second"}
            """);

        await host.Resources.ReplaceAsync(s_source, type, id, update, null, cancellationToken);
        var values = Enumerable
            .Range(1, 100)
            .Select(index => FormattableString.Invariant($"intermediate {index}"))
            .Append("final")
            .ToArray();

        var body = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimMessageUris.PatchOp },
                Operations = values.Select(value => new
                {
                    op = "replace",
                    path = "displayName",
                    value,
                }),
            });

        host.Authority.FullPolicy = new ScimSetEventPolicy
        {
            MaximumPatchOperations = values.Length,
            SelectOutboundIdentifiers = uri => new JsonObject
            {
                ["id"] = uri
                    .Split('/')[^1],
            },
        };

        return new ManyOperations(
            id,
            ScimPatchParser.Parse(body, type, maximumOperations: values.Length),
            values,
            await host.GrantAsync("full-only", ScimSetFeedOperation.Poll, cancellationToken),
            await host.GrantAsync("combined", ScimSetFeedOperation.Poll, cancellationToken));
    }

    private static async Task ArrangeDeniedPatchesAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        var type = ScimIdentityResourceTypes.User;
        var user = await host.Resources.CreateAsync(
            s_source,
            type,
            UserInput(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}
                """),
            cancellationToken);

        var even = UserPatch(
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"replace","path":"displayName","value":"even"},{"op":"replace","path":"title","value":"even"}]}
            """);

        var odd = UserPatch(
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"replace","path":"displayName","value":"odd"},{"op":"replace","path":"title","value":"odd"}]}
            """);

        for (var i = 0; i < 129; i++)
        {
            await host.Resources.PatchAsync(
                s_source,
                type,
                ResourceId(user.Resource),
                i % 2 == 0
                    ? even
                    : odd,
                null,
                cancellationToken);
        }
    }

    private sealed record ManyOperations(
        string Id,
        ImmutableArray<ScimPatchOperation> Patch,
        string[] Values,
        ScimSetFeedGrant FullOnly,
        ScimSetFeedGrant Combined
    );
}
