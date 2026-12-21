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
}
