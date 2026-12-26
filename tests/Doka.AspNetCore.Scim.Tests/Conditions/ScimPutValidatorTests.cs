using Doka.AspNetCore.Scim.Conditions;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Conditions;

public sealed class ScimPutValidatorTests
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "actor");

    // WHY: One client serves every short test host of the class.
    private static readonly HttpClient s_client = new() { Timeout = Timeout.InfiniteTimeSpan };

    [Theory]
    [InlineData("/put")]
    [InlineData("/put-transformed")]
    public async Task Put_DefaultRule_ReturnsEntityTagAndLastModified(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartAsync(null, cancellationToken);
        using var content = new StringContent("{}");

        // Act
        using var response = await s_client.PutAsync(new Uri(app.Urls.Single() + path), content, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.True(response.Content.Headers.LastModified.HasValue);
    }

    [Theory]
    [InlineData("/put")]
    [InlineData("/put-transformed")]
    public async Task Put_HttpRule_ReturnsNoValidatorAfterATransformedWrite(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartAsync(ScimPutValidatorRule.Rfc9110UntransformedOnly, cancellationToken);
        using var content = new StringContent("{}");

        // Act
        using var response = await s_client.PutAsync(new Uri(app.Urls.Single() + path), content, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.False(response.Content.Headers.LastModified.HasValue);
    }

    [Fact]
    public void Rule_UndefinedValue_ThrowsArgumentOutOfRange()
    {
        // Act
        var failure = Record.Exception(() => new ScimPutValidatorOptions { Rule = (ScimPutValidatorRule)7 });

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(failure);
    }

    private static async Task<WebApplication> StartAsync(
        ScimPutValidatorRule? rule,
        CancellationToken cancellationToken
    )
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Services.AddScimTestChallenge();
        if (rule is { } selected)
        {
            builder.Services.AddSingleton(new ScimPutValidatorOptions { Rule = selected });
        }

        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        var modified = new DateTimeOffset(
            2020,
            1,
            2,
            3,
            4,
            5,
            TimeSpan.Zero);

        app.MapPut(
            "/put",
            http => Selected()
                .WriteAsync(http, modified));

        app.MapPut(
            "/put-transformed",
            http => Selected()
                .WritePutAsync(http, "{}"u8.ToArray(), "{ }"u8.ToArray(), modified));

        await app.StartAsync(cancellationToken);

        return app;
    }

    private static ScimSelectedRepresentation Selected() => ScimSelectedRepresentation.Create(
        new JsonObject { ["id"] = "one" },
        3,
        s_scope,
        "codec1",
        true);
}
