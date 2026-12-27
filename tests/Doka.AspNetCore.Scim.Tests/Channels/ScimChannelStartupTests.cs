namespace Doka.AspNetCore.Scim.Tests.Channels;

public sealed class ScimChannelStartupTests
{
    [Fact]
    public async Task StartAsync_InvalidChannelConfiguration_StopsTheHostStart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder.Services.AddScimChannels(
            ScimResourceCatalog.Standard,
            channels => channels.Add(
                new ScimChannel(
                    "hr",
                    ScimChannelKind.Scim,
                    ScimChannelOperations.Read,
                    [ScimChannelCallerMatch.ByIssuer("https://issuer.example", "azp", "hr")],
                    [new ScimChannelResourceGrant("User", ["favoriteColor"])])));

        await using var app = builder.Build();
        app.MapGet("/ready", () => "ready");

        // Act
        var failure = await Record.ExceptionAsync(() => app.StartAsync(cancellationToken));

        // Assert
        var error = Assert.IsType<OptionsValidationException>(failure);
        Assert.False(app.Lifetime.ApplicationStarted.IsCancellationRequested);
        Assert.Contains("field path 'favoriteColor'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StartAsync_ChannelWithABlankTenantId_StopsTheHostStartAndNamesTheSetting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = Build(channels => channels.Add(
            new ScimChannel(
                "hr",
                ScimChannelKind.Scim,
                ScimChannelOperations.Read,
                [ScimChannelCallerMatch.ByIssuer("https://issuer.example", "azp", "hr")],
                [new ScimChannelResourceGrant("User", ["userName"])]) { TenantId = string.Empty }));

        // Act
        var failure = await Record.ExceptionAsync(() => app.StartAsync(cancellationToken));

        // Assert
        var error = Assert.IsType<OptionsValidationException>(failure);
        Assert.False(app.Lifetime.ApplicationStarted.IsCancellationRequested);
        Assert.Equal(["Channel 'hr' has a blank TenantId; leave it null for the default tenant."], error.Failures);
    }

    [Fact]
    public async Task StartAsync_RegistrationWithoutAnyChannel_StartsTheHost()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = Build(_ => { });

        // Act
        await app.StartAsync(cancellationToken);

        // Assert
        Assert.True(app.Lifetime.ApplicationStarted.IsCancellationRequested);
    }

    private static WebApplication Build(
        Action<ScimChannelsBuilder> channels
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder.Services.AddScimChannels(ScimResourceCatalog.Standard, channels);

        return builder.Build();
    }
}
