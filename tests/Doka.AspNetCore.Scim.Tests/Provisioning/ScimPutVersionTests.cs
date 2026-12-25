using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimPutVersionTests
{
    private const string Replacement =
        $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"subject","displayName":"Second"}""";

    [Fact]
    public async Task PostBulk_PutWithAStaleVersionOnlyInItsData_ReplacesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);
        var body = $$"""
            {"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":[
            {"method":"PUT","path":"/Users/{{created.Id()}}","data":
            {"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"subject","displayName":"Second",
            "meta":{"version":"\"stale\""}
            }
            }]}
            """;

        // Act
        var answer = await host.ReadAsync(HttpMethod.Post, "/Bulk", HttpStatusCode.OK, cancellationToken, body);

        // Assert
        Assert.Equal(
            "200",
            answer
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("application/scim+json")]
    [InlineData("application/json")]
    public async Task PutUser_WithoutAttributeRequest_ReturnsTheVersionTheFollowingGetSendsAsETag(
        string? accept
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);
        var path = "/Users/" + created.Id();

        // Act
        using var response = await host.ExchangeAsync(
            HttpMethod.Put,
            path,
            cancellationToken,
            Replacement,
            accept: accept);

        var answer = await response.ReadJsonAsync(cancellationToken);
        using var following = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken, accept: accept);
        var read = await following.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(created.Version(), answer.Version());
        Assert.Equal(following.Headers.ETag?.ToString(), answer.Version());
        Assert.Equal(read.Version(), answer.Version());
    }

    [Theory]
    [InlineData("PUT", Replacement)]
    [InlineData(
        "PATCH",
        $$"""
        {"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":[
        {"op":"replace","path":"displayName","value":"Second"}]}
        """)]
    public async Task WriteUser_ReturnedResource_ContentLocationEqualsMetaLocation(
        string method,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Parse(method),
            "/Users/" + created.Id(),
            cancellationToken,
            body);

        var answer = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var location = Assert.IsType<Uri>(response.Content.Headers.ContentLocation);
        Assert.Equal(
            answer
                .GetProperty("meta")
                .GetProperty("location")
                .GetString(),
            location.AbsoluteUri);
    }

    [Fact]
    public async Task PutUser_AnsweredAsApplicationJson_ReturnsTheVersionOfThatRepresentationOnly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);
        var path = "/Users/" + created.Id();

        // Act
        using var response = await host.ExchangeAsync(
            HttpMethod.Put,
            path,
            cancellationToken,
            Replacement,
            accept: "application/json");

        var answer = await response.ReadJsonAsync(cancellationToken);
        using var json = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken, accept: "application/json");
        using var scim = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(json.Headers.ETag?.ToString(), answer.Version());
        Assert.NotNull(scim.Headers.ETag);
        Assert.NotEqual(scim.Headers.ETag.ToString(), answer.Version());
    }

    [Fact]
    public async Task PutUser_AttributesNamingMetaVersion_ReturnsTheVersionOfThatProjectionAsTheOnlyMetaMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);
        var path = "/Users/" + created.Id();

        // Act
        using var response = await host.ExchangeAsync(
            HttpMethod.Put,
            path + "?attributes=meta.version",
            cancellationToken,
            Replacement);

        var answer = await response.ReadJsonAsync(cancellationToken);
        using var following = await host.ExchangeAsync(
            HttpMethod.Get,
            path + "?attributes=meta.version",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["id", "meta", "schemas"], Names(answer));
        Assert.Equal(["version"], Names(answer.GetProperty("meta")));
        Assert.NotEqual(created.Version(), answer.Version());
        Assert.Equal(following.Headers.ETag?.ToString(), answer.Version());
    }

    [Fact]
    public async Task PutUser_ExcludedAttributesNamingMetaVersion_OmitsOnlyTheVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);
        var path = "/Users/" + created.Id();

        // Act
        using var response = await host.ExchangeAsync(
            HttpMethod.Put,
            path + "?excludedAttributes=meta.version",
            cancellationToken,
            Replacement);

        var answer = await response.ReadJsonAsync(cancellationToken);
        using var following = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["displayName", "id", "meta", "schemas", "userName"], Names(answer));
        Assert.Equal(["created", "lastModified", "location", "resourceType"], Names(answer.GetProperty("meta")));
        Assert.NotNull(following.Headers.ETag);
        Assert.NotEqual(created.Version(), following.Headers.ETag.ToString());
    }

    [Fact]
    public async Task PutUser_AttributesNamingAnotherAttribute_ReturnsNoMeta()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);

        // Act
        using var response = await host.ExchangeAsync(
            HttpMethod.Put,
            "/Users/" + created.Id() + "?attributes=userName",
            cancellationToken,
            Replacement);

        var answer = await response.ReadJsonAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["id", "schemas", "userName"], Names(answer));
    }

    [Fact]
    public async Task PutUser_BodyCarryingAClientVersion_ReturnsTheVersionOfTheStoredResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);
        var path = "/Users/" + created.Id();
        const string claimed = "W/\\\"client\\\"";
        var body = Replacement[..^1] + $$$""","meta":{"version":"{{{claimed}}}"}}""";

        // Act
        using var response = await host.ExchangeAsync(HttpMethod.Put, path, cancellationToken, body);
        var answer = await response.ReadJsonAsync(cancellationToken);
        using var following = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual("W/\"client\"", answer.Version());
        Assert.Equal(following.Headers.ETag?.ToString(), answer.Version());
    }

    [Fact]
    public async Task PutUser_UnderTheCurrentIfMatch_ReturnsTheNewVersionInsteadOfTheRequestedOne()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("subject", cancellationToken);
        var path = "/Users/" + created.Id();

        // Act
        using var response = await host.ExchangeAsync(
            HttpMethod.Put,
            path,
            cancellationToken,
            Replacement,
            ifMatch: created.Version());

        var answer = await response.ReadJsonAsync(cancellationToken);
        using var following = await host.ExchangeAsync(HttpMethod.Get, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(created.Version(), answer.Version());
        Assert.Equal(following.Headers.ETag?.ToString(), answer.Version());
    }

    private static string[] Names(
        JsonElement value
    ) => value
        .EnumerateObject()
        .Select(member => member.Name)
        .Order(StringComparer.Ordinal)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
