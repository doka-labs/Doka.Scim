using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private const string DeleteEvent = "urn:ietf:params:scim:event:prov:delete";

    [Theory]
    [InlineData("combined")]
    [InlineData("full-only")]
    public async Task Delete_UserOnAFeed_PublishesOnlyAPayloadFreeDeleteEvent(
        string feedId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await CreateReadyUserAsync(host, cancellationToken);

        // Act
        await host.Resources.DeleteAsync(s_source, ScimIdentityResourceTypes.User, id, null, cancellationToken);
        var published = await ReadPublishedClaimsAsync(host, feedId, cancellationToken);

        // Assert
        Assert.Equal(2, published.Count);
        Assert.All(published, claims => Assert.Equal("/Users/" + id, SubjectUri(claims)));
        var events = published
            .Select(claims => Assert.Single(
                claims
                    .GetProperty("events")
                    .EnumerateObject()))
            .ToList();

        Assert.StartsWith(ProvisioningPrefix + "create:", events[0].Name, StringComparison.Ordinal);
        var deletion = events[1];
        Assert.Equal(DeleteEvent, deletion.Name);
        Assert.Empty(deletion.Value.EnumerateObject());
        Assert.DoesNotContain(
            events,
            entry => entry.Name.StartsWith("urn:ietf:params:scim:event:feed:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishFeedRemoval_SubjectWhoseDeleteTheFeedPublished_Throws409(
        bool publishedByTheHost
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await CreateReadyUserAsync(host, cancellationToken);
        if (publishedByTheHost)
        {
            await PublishOnCombinedAsync(host, "/Users/" + id, DeleteEvent, cancellationToken);
        }
        else
        {
            await host.Resources.DeleteAsync(s_source, ScimIdentityResourceTypes.User, id, null, cancellationToken);
        }

        // Act
        var error = await Record.ExceptionAsync(() => PublishOnCombinedAsync(
            host,
            "/Users/" + id,
            ScimEventUris.FeedRemove,
            cancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task PublishFeedRemoval_SubjectWithoutAPublishedDelete_StoresTheRemoval()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var deleted = await CreateReadyUserAsync(host, cancellationToken);
        var remaining = ResourceId(
            (await host.Resources.CreateAsync(
                s_source,
                ScimIdentityResourceTypes.User,
                UserInput(
                    """
                    {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"remaining"}
                    """),
                cancellationToken)).Resource);

        await host.Resources.DeleteAsync(s_source, ScimIdentityResourceTypes.User, deleted, null, cancellationToken);

        // Act
        var jti = await PublishOnCombinedAsync(
            host,
            "/Users/" + remaining,
            ScimEventUris.FeedRemove,
            cancellationToken);

        // Assert
        var original = await host.Feeds.RecoverAsync(host.Actor, "combined", false, jti, cancellationToken);
        var claims = await ClaimsAsync(original, host.Key);
        Assert.Equal("/Users/" + remaining, SubjectUri(claims));
        Assert.Equal(
            ScimEventUris.FeedRemove,
            Assert.Single(
                    claims
                        .GetProperty("events")
                        .EnumerateObject())
                .Name);
    }

    private static Task<string> PublishOnCombinedAsync(
        SetHost host,
        string subject,
        string eventUri,
        CancellationToken cancellationToken
    ) => host.Feeds.PublishAsync(
        host.Actor,
        "combined",
        "host-" + eventUri[(eventUri.LastIndexOf(':') + 1)..],
        subject,
        ScimSecurityEvents.Transition(eventUri),
        host.Clock.GetUtcNow(),
        cancellationToken);
}
