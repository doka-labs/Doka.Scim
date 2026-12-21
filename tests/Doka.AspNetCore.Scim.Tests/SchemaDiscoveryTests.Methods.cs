using System.IO;
using System.Net.Sockets;

namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    private static readonly string[] s_readMethods = ["GET", "HEAD", "OPTIONS"];

    public static TheoryData<string, string, string> CollectionMutations()
    {
        var rows = new TheoryData<string, string, string>();
        foreach (var (path, grant) in new[]
            {
                ("ServiceProviderConfig", "limits"), ("ResourceTypes", "enterprise"), ("Schemas", "enterprise"),
            })
        {
            foreach (var method in new[] { "POST", "PUT", "PATCH", "DELETE" })
            {
                rows.Add(path, grant, method);
            }
        }

        return rows;
    }

    [Theory]
    [InlineData("Schemas")]
    [InlineData("Schemas/urn:ietf:params:scim:schemas:core:2.0:User")]
    [InlineData("ResourceTypes")]
    [InlineData("ResourceTypes/User")]
    [InlineData("ServiceProviderConfig")]
    public async Task HeadDiscovery_AuthorizedDocument_ReturnsTheMetadataOfGetWithoutBody(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var get = await GetAsync(path, "accounts", cancellationToken);

        // Act
        using var head = await SendAsync(HttpMethod.Head, path, "accounts", cancellationToken);
        var content = await head.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(get.StatusCode, head.StatusCode);
        Assert.Equal(get.Content.Headers.ContentType, head.Content.Headers.ContentType);
        Assert.Equal(get.Headers.CacheControl, head.Headers.CacheControl);
        Assert.Equal(get.Headers.Vary, head.Headers.Vary);
        Assert.Equal(get.Content.Headers.ContentLocation, head.Content.Headers.ContentLocation);
        Assert.Empty(content);
    }

    [Theory]
    [InlineData("Schemas")]
    [InlineData("Schemas/urn:ietf:params:scim:schemas:core:2.0:User")]
    [InlineData("ResourceTypes")]
    [InlineData("ResourceTypes/User")]
    [InlineData("ServiceProviderConfig")]
    public async Task GetDiscovery_AuthorizedDocument_ContentLocationEqualsMetaLocation(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var get = await GetAsync(path, "accounts", cancellationToken);
        using var body = await BodyAsync(get, cancellationToken);

        // Assert
        Assert.Equal(MetaLocation(body.RootElement), get.Content.Headers.ContentLocation);
    }

    [Theory]
    [InlineData("Schemas")]
    [InlineData("Schemas/urn:ietf:params:scim:schemas:core:2.0:User")]
    [InlineData("ResourceTypes")]
    [InlineData("ResourceTypes/User")]
    [InlineData("ServiceProviderConfig")]
    public async Task GetDiscovery_IfNoneMatchAny_Returns304WithTheContentLocationOfGet(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var get = await GetAsync(path, "accounts", cancellationToken);
        using var body = await BodyAsync(get, cancellationToken);

        // Act
        using var unchanged = await SendConditionalAsync(HttpMethod.Get, path, "accounts", "*", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(MetaLocation(body.RootElement), unchanged.Content.Headers.ContentLocation);
    }

    [Theory]
    [InlineData("ServiceProviderConfig", "limits")]
    [InlineData("ResourceTypes", "enterprise")]
    [InlineData("Schemas", "enterprise")]
    public async Task OptionsDiscovery_Collection_Returns204WithTheReadMethods(
        string path,
        string grant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var options = await SendAsync(HttpMethod.Options, path, grant, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, options.StatusCode);
        Assert.Equal(s_readMethods, options.Content.Headers.Allow);
    }

    [Theory]
    [MemberData(nameof(CollectionMutations))]
    public async Task MutateDiscovery_Collection_Returns405ErrorWithTheReadMethods(
        string path,
        string grant,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(new HttpMethod(method), path, grant, cancellationToken);
        using var error = await BodyAsync(refused, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, refused.StatusCode);
        Assert.Equal(s_readMethods, refused.Content.Headers.Allow);
        Assert.Equal("405", Text(error.RootElement, "status"));
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());
    }

    [Theory]
    [InlineData("ServiceProviderConfig", "limits")]
    [InlineData("ResourceTypes", "enterprise")]
    [InlineData("Schemas", "enterprise")]
    public async Task GetDiscovery_AfterRefusedMutations_ReturnsTheUnchangedCollection(
        string path,
        string grant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var before = await GetAsync(path, grant, cancellationToken);
        using var initial = await BodyAsync(before, cancellationToken);
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            using var refused = await SendAsync(method, path, grant, cancellationToken);
        }

        // Act
        using var get = await GetAsync(path, grant, cancellationToken);
        using var current = await BodyAsync(get, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.True(JsonElement.DeepEquals(initial.RootElement, current.RootElement));
    }

    [Fact]
    public async Task OptionsResourceType_ItemHiddenFromTheCaller_Returns204WithTheReadMethods()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(HttpMethod.Options, "ResourceTypes/Hidden", "accounts", cancellationToken);
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(204, (int)response.StatusCode);
        Assert.Equal(s_readMethods, response.Content.Headers.Allow);
        Assert.Empty(content);
    }

    [Theory]
    [InlineData("DELETE")]
    [InlineData("POST")]
    public async Task MutateResourceType_ItemHiddenFromTheCaller_Returns405BeforeTheItemLookup(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            new HttpMethod(method),
            "ResourceTypes/Hidden",
            "accounts",
            cancellationToken);

        using var error = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(405, (int)response.StatusCode);
        Assert.Equal(s_readMethods, response.Content.Headers.Allow);
        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    [Fact]
    public async Task SendUnknownMethod_ResourceTypeHiddenFromTheCaller_Returns501WithoutScimType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            new HttpMethod("UNKNOWN"),
            "ResourceTypes/Hidden",
            "accounts",
            cancellationToken);

        using var error = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(501, (int)response.StatusCode);
        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    [Theory]
    [InlineData("/scim/v2/ResourceTypes/User", "get")]
    [InlineData("/scim/v2/ResourceTypes/User", "Head")]
    [InlineData("/scim/v2/ResourceTypes/User", "options")]
    [InlineData("/scim/v2/ResourceTypes/User", "Post")]
    [InlineData("/directory", "get")]
    [InlineData("/directory/Users", "options")]
    [InlineData("/directory/Users/.search", "post")]
    [InlineData("/directory/Bulk", "post")]
    [InlineData("/search-only/Users", "get")]
    [InlineData("/search-only/.search", "post")]
    public async Task SendRequest_MethodNotInUppercaseOnTheWire_Returns501Error(
        string path,
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var address = Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(address.Host, address.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var message = $"{method} {path} HTTP/1.0\r\nHost: localhost\r\nAuthorization: Bearer accounts\r\n\r\n";

        // Act
        await stream.WriteAsync(Encoding.ASCII.GetBytes(message), cancellationToken);
        var statusLine = await reader.ReadLineAsync(cancellationToken);
        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 }) { }

        using var body = JsonDocument.Parse(await reader.ReadToEndAsync(cancellationToken));

        // Assert
        Assert.Contains(" 501 ", statusLine, StringComparison.Ordinal);
        Assert.Equal("501", Text(body.RootElement, "status"));
    }

    private static Uri? MetaLocation(
        JsonElement document
    ) => document.TryGetProperty("meta", out var meta)
        ? new Uri(Assert.IsType<string>(Text(meta, "location"), exactMatch: false))
        : null;
}
