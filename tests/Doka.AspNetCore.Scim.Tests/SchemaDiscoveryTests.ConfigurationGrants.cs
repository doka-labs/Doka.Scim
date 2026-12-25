using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    private static readonly string[] s_deniedConfigurationGrants =
    [
        "config-schema-hidden",
        "deny:schemas",
        "deny:patch",
        "deny:patch.supported",
        "deny:bulk.maxPayloadSize",
        "deny:filter.maxResults",
        "deny:authenticationSchemes.type",
        "links-parent",
    ];

    public static TheoryData<string, string?> DeniedConfigurationReads()
    {
        var rows = new TheoryData<string, string?>();
        foreach (var grant in s_deniedConfigurationGrants)
        {
            rows.Add(grant, null);
            rows.Add(grant, "*");
        }

        return rows;
    }

    [Theory]
    [InlineData("enhanced")]
    [InlineData("enhanced-long")]
    public async Task GetConfiguration_SynchronousProviderWithAsyncFieldGrant_PublishesAsyncModeNone(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartSynchronousProviderAsync(cancellationToken);
        await using var running = app.StopWhenDisposed();
        using var client = CreateClient(app, "/scim/");

        // Act
        using var response = await SendAsync(client, "ServiceProviderConfig", actor, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var events = body.RootElement.GetProperty("securityEvents");
        Assert.Equal(
            "urn:example:event:provision",
            Assert
                .Single(
                    events
                        .GetProperty("eventUris")
                        .EnumerateArray())
                .GetString());

        Assert.True(events.TryGetProperty("asyncRequest", out var mode));
        Assert.Equal("none", mode.GetString());
    }

    [Fact]
    public async Task GetConfiguration_SynchronousProviderWithAsyncFieldGrant_LogsTheUnavailableModeUnderDiscovery()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var log = new ScimTestLog();
        await using var app = await StartSynchronousProviderAsync(cancellationToken, log);
        await using var running = app.StopWhenDisposed();
        using var client = CreateClient(app, "/scim/");

        // Act
        using var response = await SendAsync(client, "ServiceProviderConfig", "enhanced", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(
            log
                .Entries
                .Where(item => item.EventId == 4013)
                .ToArray());

        Assert.Equal(
            (LogLevel.Error, "Doka.AspNetCore.Scim.ScimDiscoveryEndpointExtensions"),
            (entry.Level, entry.Category));
    }

    [Fact]
    public async Task GetConfiguration_SynchronousProviderWithoutAsyncFieldGrant_PublishesEventUrisWithoutAsyncMode()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartSynchronousProviderAsync(cancellationToken);
        await using var running = app.StopWhenDisposed();
        using var client = CreateClient(app, "/scim/");

        // Act
        using var response = await SendAsync(
            client,
            "ServiceProviderConfig",
            "deny:securityEvents.asyncRequest",
            cancellationToken);

        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var events = body.RootElement.GetProperty("securityEvents");
        Assert.Equal(
            "urn:example:event:provision",
            Assert
                .Single(
                    events
                        .GetProperty("eventUris")
                        .EnumerateArray())
                .GetString());

        Assert.False(events.TryGetProperty("asyncRequest", out _));
    }

    [Fact]
    public async Task GetConfiguration_SynchronousProviderWithHiddenEventFields_OmitsSecurityEvents()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartSynchronousProviderAsync(cancellationToken);
        await using var running = app.StopWhenDisposed();
        using var client = CreateClient(app, "/scim/");

        // Act
        using var response = await SendAsync(client, "ServiceProviderConfig", "hide-event-fields", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(body.RootElement.TryGetProperty("securityEvents", out _));
        Assert.True(body.RootElement.TryGetProperty("authenticationSchemes", out _));
    }

    [Theory]
    [InlineData("deny:securityEvents")]
    [InlineData("hide-event-fields")]
    public async Task GetConfiguration_SecurityEventsDenied_ReturnsTheOtherMembersWithoutSecurityEvents(
        string grant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendConditionalAsync(
            HttpMethod.Get,
            "ServiceProviderConfig",
            grant,
            null,
            cancellationToken);

        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(body.RootElement.TryGetProperty("securityEvents", out _));
        Assert.True(body.RootElement.TryGetProperty("authenticationSchemes", out _));
    }

    [Fact]
    public async Task GetConfiguration_SynchronousProviderWithOnlyAsyncModeGranted_OmitsSecurityEvents()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartSynchronousProviderAsync(cancellationToken);
        await using var running = app.StopWhenDisposed();
        using var client = CreateClient(app, "/scim/");

        // Act
        using var response = await SendAsync(client, "ServiceProviderConfig", "async-only-hidden", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(body.RootElement.TryGetProperty("securityEvents", out _));
    }

    [Theory]
    [MemberData(nameof(DeniedConfigurationReads))]
    public async Task GetConfiguration_MandatoryFieldDenied_Returns404WithoutValidatorsOrConfiguration(
        string grant,
        string? condition
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendConditionalAsync(
            HttpMethod.Get,
            "ServiceProviderConfig",
            grant,
            condition,
            cancellationToken);

        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Headers.Location);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.Null(response.Content.Headers.LastModified);
        Assert.Equal("404", Text(body.RootElement, "status"));
        Assert.False(body.RootElement.TryGetProperty("authenticationSchemes", out _));
    }

    [Theory]
    [MemberData(nameof(DeniedConfigurationReads))]
    public async Task HeadConfiguration_MandatoryFieldDenied_Returns404WithoutValidatorsOrBody(
        string grant,
        string? condition
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendConditionalAsync(
            HttpMethod.Head,
            "ServiceProviderConfig",
            grant,
            condition,
            cancellationToken);

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Headers.Location);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.Null(response.Content.Headers.LastModified);
        Assert.Empty(content);
    }

    private static async Task<WebApplication> StartSynchronousProviderAsync(
        CancellationToken cancellationToken,
        ScimTestLog? log = null,
        IScimDiscoveryAccessResolver? resolver = null
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        if (log is not null)
        {
            builder.Logging.AddProvider(log);
        }

        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder
            .Services
            .AddScimTestTransport()
            .AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, TestAuthentication>("test", _ => { });

        if (resolver is null)
        {
            builder.Services.AddSingleton<IScimDiscoveryAccessResolver, TestResolver>();
            AddDiscoveryChannels(builder.Services);
        }
        else
        {
            builder.Services.AddSingleton(resolver);
            builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, "tenant");
        }

        builder.Services.AddScoped<IScimResourceService>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<IScimProvisioningAccessResolver, ScimDeniedProvisioningResolver>();
        builder.Services.AddScimProvider();
        var app = builder.Build();
        app.UseAuthentication();
        app
            .MapGroup("/scim")
            .MapScimProvider();

        await app.StartAsync(cancellationToken);

        return app;
    }
}
