using Doka.Scim.Protocol.Async;
using Doka.Scim.ReferenceHost;
using Microsoft.Extensions.Configuration;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>A feed in Scim:SecurityEvents pushes notices of its client's inventory to the configured receiver.</summary>
public sealed partial class ReferenceHostTests
{
    private static readonly string[] s_noticeUris =
    [
        ScimEventUris.CreateNotice, ScimEventUris.PutNotice, ScimEventUris.PatchNotice, ScimEventUris.Delete,
    ];

    [Fact]
    public async Task ServiceProviderConfig_FeedConfigured_PublishesTheDeliveredEventUris()
    {
        // Arrange
        using var material = new EventMaterial();
        await using var receiver = await SetReceiver.StartAsync(TestCancellationToken);
        await using var host = await StartWithFeedAsync(material, receiver);

        // Act
        var (anonymous, writer) = await ReadConfigurationsAsync(host);

        // Assert
        Assert.Equal(s_noticeUris, EventUris(anonymous));
        Assert.Equal(s_noticeUris, EventUris(writer));
    }

    [Fact]
    public async Task ServiceProviderConfig_ClientWithoutFeed_OmitsSecurityEvents()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        using var material = new EventMaterial();
        await using var receiver = await SetReceiver.StartAsync(cancellationToken);
        await using var host = await StartWithFeedAsync(material, receiver);

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "ServiceProviderConfig", "reader", cancellationToken);

        using var document = await ReferenceHost.ParseAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(document.RootElement.TryGetProperty("securityEvents", out _));
    }

    [Fact]
    public async Task Post_FeedConfigured_PushesTheCreateNoticeToTheReceiver()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        using var material = new EventMaterial();
        await using var receiver = await SetReceiver.StartAsync(cancellationToken);
        await using var host = await StartWithFeedAsync(material, receiver);

        // Act
        var id = await host.CreateAsync("Users", "writer", UserJson);
        var received = await receiver.NextAsync(cancellationToken);
        var claims = ScimSetCodec.Verify(received.Token, ServiceBase, FeedAudience, material.VerificationKey);

        // Assert
        Assert.Equal(
            ("Bearer " + FeedToken, "application/secevent+jwt"),
            (received.Authorization, received.ContentType));

        Assert.Contains(
            "id",
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.CreateNotice)
                .GetProperty("attributes")
                .EnumerateArray()
                .Select(name => name.GetString()));

        Assert.Equal(
            "/Users/" + id,
            claims
                .GetProperty("sub_id")
                .GetProperty("uri")
                .GetString());
    }

    [Fact]
    public async Task Post_ClientOfAnotherTenant_StagesNoPublicationForTheFeed()
    {
        // Arrange
        using var material = new EventMaterial();
        await using var receiver = await SetReceiver.StartAsync(TestCancellationToken);
        await using var host = await StartWithFeedAsync(material, receiver);

        // Act
        await host.CreateAsync("Users", "foreign-writer", UserJson);
        var staged = await host.ReadStoreAsync(db => db
            .Set<ScimSetDelivery>()
            .CountAsync(TestCancellationToken));

        // Assert
        Assert.Equal(0, staged);
    }

    [Theory]
    [InlineData("Poll", "application/json", "{}")]
    [InlineData("Push", "application/secevent+jwt", "a.b.c")]
    public async Task PostFeedEndpoint_ProvisioningClient_Returns404(
        string endpoint,
        string mediaType,
        string body
    )
    {
        // Arrange
        using var material = new EventMaterial();
        await using var receiver = await SetReceiver.StartAsync(TestCancellationToken);
        await using var host = await StartWithFeedAsync(material, receiver);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "Events/" + FeedId + "/" + endpoint,
            "writer",
            new ReferenceHost.SignedRequest
            {
                Json = body,
                MediaType = mediaType,
            },
            TestCancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void Build_FeedForAnUnknownClient_IsRejected()
    {
        // Arrange
        using var material = new EventMaterial();
        var settings = BaseSettings(Issuer);
        ConfigureClient(settings, 0, "writer", "tenant-a", true);
        foreach (var (key, value) in material.Feed(new Uri("https://receiver.example/events")))
        {
            settings[key] = value;
        }

        settings["Scim:SecurityEvents:Feeds:0:Client"] = "unknown";
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);

        // Act
        var error = Record.Exception(() => ReferenceHostApplication.Build(builder));

        // Assert
        var rejection = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("Scim:SecurityEvents:Feeds", rejection.Message, StringComparison.Ordinal);
    }

    private Task<ReferenceHost> StartWithFeedAsync(
        EventMaterial material,
        SetReceiver receiver
    ) => ReferenceHost.StartAsync(this, "migrated", material.Feed(receiver.Endpoint), receiver.Trust);

    private static string[] EventUris(
        JsonElement configuration
    ) => configuration
        .GetProperty("securityEvents")
        .GetProperty("eventUris")
        .EnumerateArray()
        .Select(uri => uri.GetString() ?? string.Empty)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
