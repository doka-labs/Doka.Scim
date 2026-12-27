using System.IO;
using Doka.AspNetCore.Scim.Conditions;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Conditions;

public sealed class ScimPutValidatorTests
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "actor");

    private static readonly DateTimeOffset s_modified = new(
        2020,
        1,
        2,
        3,
        4,
        5,
        TimeSpan.Zero);

    // WHY: One client serves every short test host of the class.
    private static readonly HttpClient s_client = new() { Timeout = Timeout.InfiniteTimeSpan };

    [Theory]
    [InlineData("/put")]
    [InlineData("/put-transformed")]
    [InlineData("/put-preset")]
    public async Task Put_DefaultRuleWithoutProofOfUnchangedStorage_ReturnsTheEntityTag(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartAsync(null, cancellationToken);

        // Act
        using var response = await PutAsync(app, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            Selected()
                .EntityTag,
            response.Headers.ETag?.ToString());
    }

    [Theory]
    [InlineData("/put")]
    [InlineData("/put-transformed")]
    [InlineData("/put-preset")]
    public async Task Put_DefaultRuleWithoutProofOfUnchangedStorage_ReturnsNoLastModified(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartAsync(null, cancellationToken);

        // Act
        using var response = await PutAsync(app, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Content.Headers.LastModified);
    }

    [Theory]
    [InlineData("/put")]
    [InlineData("/put-transformed")]
    [InlineData("/put-preset")]
    public async Task Put_HttpRuleWithoutProofOfUnchangedStorage_ReturnsNoValidator(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartAsync(ScimPutValidatorRule.Rfc9110UntransformedOnly, cancellationToken);

        // Act
        using var response = await PutAsync(app, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Content.Headers.LastModified);
    }

    [Theory]
    [InlineData(ScimPutValidatorRule.Rfc7644EntityTagHeader)]
    [InlineData(ScimPutValidatorRule.Rfc9110UntransformedOnly)]
    public async Task Put_ProvenUnchangedStorage_ReturnsBothValidators(
        ScimPutValidatorRule rule
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartAsync(rule, cancellationToken);
        var address = new Uri(app.Urls.Single());
        using var content = new ByteArrayContent(
            await s_client.GetByteArrayAsync(new Uri(address, "/selected"), cancellationToken));

        // Act
        using var response = await s_client.PutAsync(new Uri(address, "/put-unchanged"), content, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            Selected()
                .EntityTag,
            response.Headers.ETag?.ToString());

        Assert.Equal(s_modified, response.Content.Headers.LastModified);
    }

    [Theory]
    [InlineData("/put-unchanged-preset", false)]
    [InlineData("/put-unchanged-preset-passed", true)]
    public async Task Put_ProvenUnchangedStorageWithAnEarlierTimeInTheHeaders_ReturnsOnlyThePassedTime(
        string path,
        bool passed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartAsync(null, cancellationToken);
        var address = new Uri(app.Urls.Single());
        using var content = new ByteArrayContent(
            await s_client.GetByteArrayAsync(new Uri(address, "/selected"), cancellationToken));

        // Act
        using var response = await s_client.PutAsync(new Uri(address, path), content, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            passed
                ? s_modified
                : null,
            response.Content.Headers.LastModified);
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
        app.MapPut(
            "/put",
            http => Selected()
                .WriteAsync(http, s_modified));

        app.MapPut(
            "/put-preset",
            http =>
            {
                http.Response.Headers.LastModified = s_modified.ToString("R", CultureInfo.InvariantCulture);

                return Selected()
                    .WriteAsync(http);
            });

        app.MapPut(
            "/put-transformed",
            http => Selected()
                .WritePutAsync(http, "{}"u8.ToArray(), "{ }"u8.ToArray(), s_modified));

        app.MapPut("/put-unchanged", http => WriteUnchangedAsync(http, null, s_modified));
        app.MapPut("/put-unchanged-preset", http => WriteUnchangedAsync(http, s_modified.AddDays(-1), null));
        app.MapPut(
            "/put-unchanged-preset-passed",
            http => WriteUnchangedAsync(http, s_modified.AddDays(-1), s_modified));

        app.MapGet(
            "/selected",
            http => Selected()
                .WriteAsync(http, s_modified));

        await app.StartAsync(cancellationToken);

        return app;
    }

    /// <summary>Answers a PUT whose body is stored unchanged, with an optional time already in the headers.</summary>
    private static async Task WriteUnchangedAsync(
        HttpContext http,
        DateTimeOffset? preset,
        DateTimeOffset? lastModified
    )
    {
        if (preset is { } earlier)
        {
            http.Response.Headers.LastModified = earlier.ToString("R", CultureInfo.InvariantCulture);
        }

        using var buffer = new MemoryStream();
        await http.Request.Body.CopyToAsync(buffer, http.RequestAborted);
        var stored = buffer.ToArray();
        await Selected()
            .WritePutAsync(http, stored, stored, lastModified);
    }

    private static async Task<HttpResponseMessage> PutAsync(
        WebApplication app,
        string path,
        CancellationToken cancellationToken
    )
    {
        using var content = new StringContent("{}");

        return await s_client.PutAsync(new Uri(app.Urls.Single() + path), content, cancellationToken);
    }

    private static ScimSelectedRepresentation Selected() => ScimSelectedRepresentation.Create(
        new JsonObject { ["id"] = "one" },
        3,
        s_scope,
        "codec1",
        true);
}
