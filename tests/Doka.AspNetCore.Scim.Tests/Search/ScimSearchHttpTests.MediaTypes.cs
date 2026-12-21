using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on the negotiated response media type and the HEAD length.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData("GET", "Users", null, 200, "application/scim+json")]
    [InlineData("GET", "Users", "application/json;q=1, application/scim+json;q=0.1", 200, "application/scim+json")]
    [InlineData("GET", "Users", "*/*;q=1, application/*;q=0, application/json;q=0.2", 200, "application/json")]
    [InlineData("GET", "Users", "application/json;q=0, application/scim+json;q=0", 200, "application/scim+json")]
    [InlineData("GET", "Users", "application/scim+json;profile=custom, application/json", 200, "application/json")]
    [InlineData("HEAD", "Schemas", "application/scim+json;q=0, application/*", 200, "application/json")]
    [InlineData("GET", "Users?count=broken", "application/json, application/scim+json;q=0", 400, "application/json")]
    [InlineData("GET", "Users", "application/json", 200, "application/json")]
    [InlineData("HEAD", "Users", "application/json", 200, "application/json")]
    [InlineData("POST", "Users/.search", "application/json", 200, "application/json")]
    [InlineData("GET", "Users", "application/*", 200, "application/scim+json")]
    [InlineData("GET", "Users", "application/scim+json;q=0, */*;q=1", 200, "application/json")]
    [InlineData("GET", "Users", "text/plain", 200, "application/scim+json")]
    [InlineData("GET", "ServiceProviderConfig", "application/json", 200, "application/json")]
    [InlineData("GET", "Users?count=broken", "application/json", 400, "application/json")]
    public async Task Request_AcceptHeader_NegotiatesAMediaTypeWithoutParametersAndVariesByAccept(
        string method,
        string path,
        string? accept,
        int status,
        string mediaType
    )
    {
        // Arrange
        using var request = NegotiationRequest(method, path, accept);

        // Act
        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(mediaType, response.Content.Headers.ContentType?.ToString());
        Assert.Contains("Accept", response.Headers.Vary, StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Schemas", "application/scim+json;q=0, application/*")]
    [InlineData("Users", "application/json")]
    public async Task Head_NegotiatedMediaType_SendsNoBody(
        string path,
        string accept
    )
    {
        // Arrange
        using var request = NegotiationRequest("HEAD", path, accept);

        // Act
        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("GET", "Users", null)]
    [InlineData("GET", "Users", "application/json;q=1, application/scim+json;q=0.1")]
    [InlineData("GET", "Users", "*/*;q=1, application/*;q=0, application/json;q=0.2")]
    [InlineData("GET", "Users", "application/json;q=0, application/scim+json;q=0")]
    [InlineData("GET", "Users", "application/scim+json;profile=custom, application/json")]
    [InlineData("GET", "Users?count=broken", "application/json, application/scim+json;q=0")]
    [InlineData("GET", "Users", "application/json")]
    [InlineData("POST", "Users/.search", "application/json")]
    [InlineData("GET", "Users", "application/*")]
    [InlineData("GET", "Users", "application/scim+json;q=0, */*;q=1")]
    [InlineData("GET", "Users", "text/plain")]
    [InlineData("GET", "ServiceProviderConfig", "application/json")]
    [InlineData("GET", "Users?count=broken", "application/json")]
    public async Task GetOrPost_NegotiatedMediaType_SendsAScimMessageWithItsSchemas(
        string method,
        string path,
        string? accept
    )
    {
        // Arrange
        using var request = NegotiationRequest(method, path, accept);

        // Act
        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        var bytes = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(bytes);
        Assert.True(body.RootElement.TryGetProperty("schemas", out _));
    }

    [Fact]
    public async Task Get_UserPageAsJsonAndAsScimJson_DiffersOnlyInTheVersionTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateAsync("media-user", cancellationToken);
        const string path = "Users?startIndex=1&count=10";

        // Act
        var scim = await ReadAsMediaTypeAsync(path, "alice", "application/scim+json", cancellationToken);
        var json = await ReadAsMediaTypeAsync(path, "alice", "application/json", cancellationToken);

        // Assert
        Assert.Equal((200, "application/scim+json"), (scim.Status, scim.MediaType));
        Assert.Equal((200, "application/json"), (json.Status, json.MediaType));
        var scimPage = Assert.IsType<JsonObject>(JsonNode.Parse(scim.Bytes));
        var jsonPage = Assert.IsType<JsonObject>(JsonNode.Parse(json.Bytes));
        var scimMeta = PageMeta(scimPage);
        var jsonMeta = PageMeta(jsonPage);
        Assert.NotEqual(
            scimMeta["version"]
                ?.GetValue<string>(),
            jsonMeta["version"]
                ?.GetValue<string>());

        scimMeta.Remove("version");
        jsonMeta.Remove("version");
        Assert.True(JsonNode.DeepEquals(scimPage, jsonPage));
    }

    [Theory]
    [InlineData("Schemas", "cap-wire", 200)]
    [InlineData("Users?count=broken", "alice", 400)]
    public async Task Get_SchemasOrAnErrorAsJsonAndAsScimJson_SendsTheSameBytes(
        string path,
        string actor,
        int status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var scim = await ReadAsMediaTypeAsync(path, actor, "application/scim+json", cancellationToken);
        var json = await ReadAsMediaTypeAsync(path, actor, "application/json", cancellationToken);

        // Assert
        Assert.Equal((status, "application/scim+json"), (scim.Status, scim.MediaType));
        Assert.Equal((status, "application/json"), (json.Status, json.MediaType));
        Assert.NotEmpty(scim.Bytes);
        Assert.Equal(scim.Bytes, json.Bytes);
    }

    [Theory]
    [InlineData("Users?count=broken", "alice", 400, false)]
    [InlineData("ServiceProviderConfig", "cap-wire", 200, false)]
    [InlineData("Users?count=broken", "alice", 400, true)]
    [InlineData("ServiceProviderConfig", "cap-wire", 200, true)]
    [InlineData("Users", "alice", 200, true)]
    public async Task Head_NegotiatedJson_ReportsTheStatusTypeEncodingAndLengthOfTheGet(
        string path,
        string actor,
        int status,
        bool gzip
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var get = await SendJsonAsync(HttpMethod.Get, path, actor, gzip, cancellationToken);

        // WHY: Once the body is buffered, HttpClient reports its computed length instead of the header on the wire.
        var getLength = get.Content.Headers.ContentLength;
        var expected = await get.Content.ReadAsByteArrayAsync(cancellationToken);

        // Act
        using var head = await SendJsonAsync(HttpMethod.Head, path, actor, gzip, cancellationToken);

        // Assert
        Assert.NotEmpty(expected);
        Assert.Equal(status, (int)get.StatusCode);
        Assert.Equal(get.StatusCode, head.StatusCode);
        Assert.Equal("application/json", head.Content.Headers.ContentType?.ToString());
        Assert.Equal(get.Content.Headers.ContentEncoding.ToArray(), head.Content.Headers.ContentEncoding.ToArray());
        Assert.Equal(getLength, head.Content.Headers.ContentLength);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    [Theory]
    [InlineData("Users?count=broken", "alice")]
    [InlineData("ServiceProviderConfig", "cap-wire")]
    public async Task Get_JsonWithoutCompression_SendsTheIdentityEncodingWithTheBodyLength(
        string path,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var get = await SendJsonAsync(HttpMethod.Get, path, actor, false, cancellationToken);

        // Assert
        var body = await get.Content.ReadAsByteArrayAsync(cancellationToken);
        Assert.Empty(get.Content.Headers.ContentEncoding);
        Assert.Equal(body.LongLength, get.Content.Headers.ContentLength);
    }

    [Theory]
    [InlineData("Users?count=broken", "alice")]
    [InlineData("ServiceProviderConfig", "cap-wire")]
    [InlineData("Users", "alice")]
    public async Task Get_JsonWithGzipAccepted_SendsTheGzipEncodingWithAnyAnnouncedLengthOfTheWireBody(
        string path,
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var get = await SendJsonAsync(HttpMethod.Get, path, actor, true, cancellationToken);

        // Assert
        var body = await get.Content.ReadAsByteArrayAsync(cancellationToken);
        Assert.Equal("gzip", Assert.Single(get.Content.Headers.ContentEncoding));

        // WHY: A compressed body may be streamed in chunks; then no length is announced at all.
        Assert.Contains(get.Content.Headers.ContentLength, new long?[] { null, body.LongLength });
    }

    private static HttpRequestMessage NegotiationRequest(
        string method,
        string path,
        string? accept
    )
    {
        var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            path is "ServiceProviderConfig" or "Schemas"
                ? "cap-wire"
                : "alice");

        if (accept is not null)
        {
            request.Headers.Accept.ParseAdd(accept);
        }

        request.Headers.AcceptCharset.ParseAdd("utf-8;q=0");
        if (method == "POST")
        {
            request.Content = new StringContent(
                new JsonObject { ["schemas"] = new JsonArray(SearchSchema) }.ToJsonString(),
                Encoding.UTF8,
                "application/scim+json");
        }

        return request;
    }

    private static JsonObject PageMeta(
        JsonObject page
    ) => page["Resources"]
            ?.AsArray()
            .Single()?["meta"]
            ?.AsObject()
        ?? throw new InvalidOperationException("The page holds no single resource with metadata.");

    private async Task<MediaRead> ReadAsMediaTypeAsync(
        string path,
        string actor,
        string mediaType,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actor);
        request.Headers.Accept.ParseAdd(mediaType);
        using var response = await Client.SendAsync(request, cancellationToken);

        return new MediaRead(
            (int)response.StatusCode,
            response.Content.Headers.ContentType?.ToString(),
            await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    private async Task<HttpResponseMessage> SendJsonAsync(
        HttpMethod method,
        string path,
        string actor,
        bool gzip,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actor);
        request.Headers.Accept.ParseAdd("application/json");
        if (gzip)
        {
            request.Headers.AcceptEncoding.ParseAdd("gzip");
        }

        return await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    /// <summary>The status, the media type and the body of one negotiated read.</summary>
    private sealed record MediaRead(
        int Status,
        string? MediaType,
        byte[] Bytes
    );
}
