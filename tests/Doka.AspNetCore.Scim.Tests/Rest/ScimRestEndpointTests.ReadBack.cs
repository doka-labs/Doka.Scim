namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    /// <summary>A format whose role field is stored upper case and read back lower case.</summary>
    private static ScimRestChannelOptions ReadBackChannel(
        Func<JsonElement, JsonElement> convertBack
    ) => new(
        "hr",
        new ScimRestResource(
            new ScimImportMap(
                ScimIdentityResourceTypes.User,
                [
                    new ScimImportField(["number"], new ScimFilterPath(null, "externalId", null)),
                    new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                    new ScimImportField(
                        ["role"],
                        new ScimFilterPath(null, "title", null),
                        value => JsonSerializer.SerializeToElement(
                            value
                                .GetString()
                                ?.ToUpperInvariant()),
                        convertBack),
                ]),
            ["number"],
            new ScimFilterPath(null, "externalId", null)),
        null);

    private static JsonElement Lower(
        JsonElement value
    ) => JsonSerializer.SerializeToElement(
        value
            .GetString()
            ?.ToLowerInvariant());

    [Fact]
    public async Task Get_ConvertedFieldWithAReadBackConversion_RendersTheConvertedBackValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, channel: ReadBackChannel(Lower));
        await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, """{"login":"grace","role":"Lead"}""");

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-7", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal("lead", Text(answer.Body, "role"));
        var page = await host.ReadScimAsync("/Users?filter=externalId%20eq%20%22P-7%22", cancellationToken);
        Assert.Equal(
            "LEAD",
            page
                .GetProperty("Resources")[0]
                .GetProperty("title")
                .GetString());
    }

    [Fact]
    public async Task Get_ReadBackConversionThatGivesNull_LeavesTheFieldOut()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            channel: ReadBackChannel(_ => JsonSerializer.SerializeToElement<string?>(null)));

        await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, """{"login":"grace","role":"Lead"}""");

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-7", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.False(answer.Body.TryGetProperty("role", out _));
        Assert.Equal("grace", Text(answer.Body, "login"));
    }

    [Fact]
    public async Task Get_ReadBackConversionThatFails_Returns500ProblemWithoutHostDetail()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            channel: ReadBackChannel(_ => throw new InvalidOperationException("host secret")));

        await host.SendAsync(HttpMethod.Put, "/users/P-7", cancellationToken, """{"login":"grace","role":"Lead"}""");

        // Act
        var answer = await host.SendAsync(HttpMethod.Get, "/users/P-7", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, answer.Status);
        Assert.Equal("application/problem+json", answer.MediaType);
        Assert.DoesNotContain("host secret", answer.Text, StringComparison.Ordinal);
    }
}
