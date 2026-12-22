using Doka.Scim.Protocol.Events;
using Doka.Scim.ReferenceHost;
using Microsoft.Extensions.Configuration;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>Scim:SecurityEvents is checked when the host is built; only the host's own worker uses a feed.</summary>
public sealed partial class ReferenceHostTests
{
    [Theory]
    [InlineData("Scim:SecurityEvents:AsyncRequest", "sometimes", "AsyncRequest")]
    [InlineData("Scim:SecurityEvents:SigningKey", null, "SigningKey")]
    public void Build_InvalidSecurityEventSetting_IsRejected(
        string key,
        string? value,
        string named
    )
    {
        // Arrange
        using var material = new EventMaterial();
        var settings = EventSettings(material);
        settings[key] = value;

        // Act
        var error = Record.Exception(() => BuildWith(settings));

        // Assert
        var rejection = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains(named, rejection.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_TwoFeedsWithOneId_IsRejected()
    {
        // Arrange
        using var material = new EventMaterial();
        var settings = EventSettings(material);
        settings["Scim:SecurityEvents:Feeds:1:Id"] = FeedId;
        settings["Scim:SecurityEvents:Feeds:1:Client"] = "writer";
        settings["Scim:SecurityEvents:Feeds:1:Endpoint"] = "https://second.example/events";
        settings["Scim:SecurityEvents:Feeds:1:Audience"] = "https://second.example/events";
        settings["Scim:SecurityEvents:Feeds:1:Token"] = "second-token";

        // Act
        var error = Record.Exception(() => BuildWith(settings));

        // Assert
        var rejection = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("own Id", rejection.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_SigningKeyOutsideP256_IsRejected()
    {
        // Arrange
        using var material = new EventMaterial();
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var path = Path.Combine(Path.GetDirectoryName(material.KeyFile) ?? ".", "p384.pem");
        File.WriteAllText(path, other.ExportPkcs8PrivateKeyPem());
        var settings = EventSettings(material);
        settings["Scim:SecurityEvents:SigningKey"] = path;

        // Act
        var error = Record.Exception(() => BuildWith(settings));

        // Assert
        var rejection = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("P-256", rejection.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FeedAuthority_HostPublisher_GrantsTransmission()
    {
        // Arrange
        using var material = new EventMaterial();
        await using var app = BuildWith(EventSettings(material));
        var directory = app.Services.GetRequiredService<IScimPushFeedDirectory>();
        var feed = Assert.Single(await directory.ActiveAsync(TestCancellationToken));

        // Act
        var grant = await app
            .Services
            .GetRequiredService<IScimSetFeedAuthority>()
            .ResolveAsync(feed.Caller, feed.FeedId, ScimSetFeedOperation.Transmit, TestCancellationToken);

        // Assert
        Assert.NotNull(grant);
        Assert.Equal(
            (FeedId, "tenant-a", "directory", FeedAudience),
            (grant.Feed.FeedId, grant.Feed.Scope.TenantId, grant.Feed.Scope.SourceId, grant.Feed.Audience));
    }

    [Theory]
    [InlineData(ScimSetFeedOperation.Transmit)]
    [InlineData(ScimSetFeedOperation.Publish)]
    [InlineData(ScimSetFeedOperation.Recover)]
    [InlineData(ScimSetFeedOperation.Poll)]
    [InlineData(ScimSetFeedOperation.Receive)]
    public async Task FeedAuthority_ProvisioningClient_GrantsNothing(
        ScimSetFeedOperation operation
    )
    {
        // Arrange
        using var material = new EventMaterial();
        await using var app = BuildWith(EventSettings(material));

        // Act
        var grant = await app
            .Services
            .GetRequiredService<IScimSetFeedAuthority>()
            .ResolveAsync(ConfiguredCaller("writer"), FeedId, operation, TestCancellationToken);

        // Assert
        Assert.Null(grant);
    }

    [Theory]
    [InlineData(ScimSetFeedOperation.Poll)]
    [InlineData(ScimSetFeedOperation.Receive)]
    [InlineData(ScimSetFeedOperation.Process)]
    public async Task FeedAuthority_HostPublisherForAnotherOperation_GrantsNothing(
        ScimSetFeedOperation operation
    )
    {
        // Arrange
        using var material = new EventMaterial();
        await using var app = BuildWith(EventSettings(material));
        var feed = Assert.Single(
            await app
                .Services
                .GetRequiredService<IScimPushFeedDirectory>()
                .ActiveAsync(TestCancellationToken));

        // Act
        var grant = await app
            .Services
            .GetRequiredService<IScimSetFeedAuthority>()
            .ResolveAsync(feed.Caller, feed.FeedId, operation, TestCancellationToken);

        // Assert
        Assert.Null(grant);
    }

    /// <summary>Returns settings with the writer of tenant-a, asynchronous requests and one feed for the writer.</summary>
    private static Dictionary<string, string?> EventSettings(
        EventMaterial material
    )
    {
        var settings = BaseSettings(Issuer);
        settings["ConnectionStrings:Scim"] = "Server=127.0.0.1;Port=1;Database=unused";
        ConfigureClient(settings, 0, "writer", "tenant-a", true);
        foreach (var (key, value) in material.Feed(new Uri("https://receiver.example/events")))
        {
            settings[key] = value;
        }

        settings["Scim:SecurityEvents:AsyncRequest"] = "request";

        return settings;
    }

    private static WebApplication BuildWith(
        Dictionary<string, string?> settings
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);

        return ReferenceHostApplication.Build(builder);
    }
}
