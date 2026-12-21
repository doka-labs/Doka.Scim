using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task Publish_PreSignedSubjectOutsideTheDisclosureOfTheFeed_Throws403(
        int step
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var receiver = SubscriberDisclosure("subscriber-123");
        var original = SignWithIdentifiers(host, null, "/Users/1", receiver);
        for (var earlier = 1; earlier < step; earlier++)
        {
            await ArrangePreSignedStepAsync(host, original, receiver, earlier, cancellationToken);
        }

        var feedId = ConfigurePreSignedStep(host, receiver, step);

        // Act
        var error = await Record.ExceptionAsync(() => host.Feeds.PublishAsync(
            host.Actor,
            feedId,
            original,
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task Publish_PreSignedSubjectWithTheExactDisclosureOfTheFeed_KeepsTheOriginal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var receiver = SubscriberDisclosure("subscriber-123");
        var original = SignWithIdentifiers(host, null, "/Users/1", receiver);
        for (var earlier = 1; earlier < 4; earlier++)
        {
            await ArrangePreSignedStepAsync(host, original, receiver, earlier, cancellationToken);
        }

        ConfigurePreSignedStep(host, receiver, 4);

        // Act
        var id = await host.Feeds.PublishAsync(host.Actor, "combined", original, cancellationToken);
        var recovered = await host.Feeds.RecoverAsync(host.Actor, "combined", false, id, cancellationToken);

        // Assert
        Assert.Equal(original, recovered);
    }

    [Fact]
    public async Task Publish_UnregisteredSubjectCollection_PublishesOnlyTheUri()
    {
        // Arrange
        const string subject = "/Unregistered/52";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        host.Authority.CombinedSubjects = SubscriberDisclosure("subscriber-52");
        host.Authority.RecipientRead = (_, field) => field != "externalId";

        // Act
        var id = await host.Feeds.PublishAsync(
            host.Actor,
            "combined",
            "update",
            subject,
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            host.Clock.GetUtcNow(),
            cancellationToken);

        var published = await host.Feeds.RecoverAsync(host.Actor, "combined", false, id, cancellationToken);
        var claims = await ClaimsAsync(published, host.Key);

        // Assert
        Assert.IsType<string>(published);
        var identity = claims.GetProperty("sub_id");
        Assert.Equal(subject, Text(identity, "uri"));
        Assert.False(identity.TryGetProperty("externalId", out _));
    }

    [Fact]
    public async Task Publish_PreSignedOriginalEnrichedForAnUnregisteredSubjectCollection_Throws403()
    {
        // Arrange
        const string subject = "/Unregistered/52";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var candidates = SubscriberDisclosure("subscriber-52");
        host.Authority.CombinedSubjects = candidates;
        host.Authority.RecipientRead = (_, field) => field != "externalId";
        await host.Feeds.PublishAsync(
            host.Actor,
            "combined",
            "update",
            subject,
            ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
            host.Clock.GetUtcNow(),
            cancellationToken);

        var original = SignWithIdentifiers(host, "update", subject, candidates);

        // Act
        var error = await Record.ExceptionAsync(() => host.Feeds.PublishAsync(
            host.Actor,
            "combined",
            original,
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    private static ScimSetEventPolicy SubscriberDisclosure(
        string externalId
    ) => new() { SelectOutboundIdentifiers = _ => new JsonObject { ["externalId"] = externalId } };

    private static string SignWithIdentifiers(
        SetHost host,
        string? transaction,
        string subject,
        ScimSetEventPolicy identifiers
    ) => ScimSetCodec.Sign(
        "issuer",
        "audience",
        transaction,
        subject,
        ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
        host.Clock.GetUtcNow(),
        null,
        host.Signing,
        identifiers);

    private static string ConfigurePreSignedStep(
        SetHost host,
        ScimSetEventPolicy receiver,
        int step
    )
    {
        switch (step)
        {
            case 1:
                break;
            case 2:
                host.Authority.CombinedSubjects = SubscriberDisclosure("another-user");
                break;
            case 3:
                host.Authority.CombinedSubjects = receiver;
                host.Authority.RecipientRead = (_, field) => field != "externalId";
                break;
            case 4:
                host.Authority.RecipientRead = null;
                break;
            case 5:
                return "full-only";
            default:
                throw new ArgumentOutOfRangeException(nameof(step));
        }

        return "combined";
    }

    private static async Task ArrangePreSignedStepAsync(
        SetHost host,
        string original,
        ScimSetEventPolicy receiver,
        int step,
        CancellationToken cancellationToken
    )
    {
        var feedId = ConfigurePreSignedStep(host, receiver, step);
        if (step == 4)
        {
            await host.Feeds.PublishAsync(host.Actor, feedId, original, cancellationToken);
            return;
        }

        await ArrangeRefusalAsync(() => host.Feeds.PublishAsync(host.Actor, feedId, original, cancellationToken), 403);
    }
}
