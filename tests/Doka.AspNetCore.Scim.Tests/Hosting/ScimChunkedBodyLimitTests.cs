using System.IO;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimChunkedBodyLimitTests
{
    private const int DefaultBodyBytes = 10485760;
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";

    [Theory]
    [InlineData("POST", "/Users", "user")]
    [InlineData("PUT", "/Users/{id}", "user")]
    [InlineData("PATCH", "/Users/{id}", "patch")]
    [InlineData("POST", "/Users/.search", "search")]
    [InlineData("POST", "/.search", "search")]
    [InlineData("POST", "/Groups", "group")]
    [InlineData("POST", "/Bulk", "bulk")]
    public async Task Send_ChunkedBodyOneByteOverTheDefaultLimit_Returns413WithoutWriting(
        string method,
        string path,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        // Act
        using var response = await SendChunkedAsync(
            host,
            method,
            path.Replace("{id}", id, StringComparison.Ordinal),
            Body(body)
                .PadRight(DefaultBodyBytes + 1),
            cancellationToken);

        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var (usersStatus, users) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);
        var (groupsStatus, groups) = await host.AnswerAsync(HttpMethod.Get, "/Groups", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, usersStatus);
        Assert.Equal(HttpStatusCode.OK, groupsStatus);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(
            "413",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            "The request payload exceeds 10485760 bytes.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.Equal(
            "existing",
            after
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            1,
            users
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            0,
            groups
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData("POST", "/Users", "user", HttpStatusCode.Created)]
    [InlineData("PUT", "/Users/{id}", "user", HttpStatusCode.OK)]
    [InlineData("PATCH", "/Users/{id}", "patch", HttpStatusCode.OK)]
    [InlineData("POST", "/Users/.search", "search", HttpStatusCode.OK)]
    [InlineData("POST", "/.search", "search", HttpStatusCode.OK)]
    [InlineData("POST", "/Groups", "group", HttpStatusCode.Created)]
    [InlineData("POST", "/Bulk", "bulk", HttpStatusCode.OK)]
    public async Task Send_ChunkedBodyOfExactlyTheDefaultLimit_IsProcessed(
        string method,
        string path,
        string body,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        // Act
        using var response = await SendChunkedAsync(
            host,
            method,
            path.Replace("{id}", id, StringComparison.Ordinal),
            Body(body)
                .PadRight(DefaultBodyBytes),
            cancellationToken);

        // Assert
        Assert.Equal(expected, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> SendChunkedAsync(
        ScimProviderTestHost host,
        string method,
        string path,
        string body,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            new HttpMethod(method),
            new Uri(ScimProviderTestHost.BasePath + path, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.TransferEncodingChunked = true;
        request.Content = new StreamContent(new UnknownLength(Encoding.UTF8.GetBytes(body)));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/scim+json");
        if (request.Content.Headers.ContentLength is not null)
        {
            throw new InvalidOperationException("The body has a known length and would not be sent in chunks.");
        }

        return await host.Client.SendAsync(request, cancellationToken);
    }

    private static string Body(
        string kind
    ) => kind switch
    {
        "user" => $$"""{"schemas":["{{UserSchema}}"],"userName":"replacement"}""",
        "group" => $$"""{"schemas":["{{GroupSchema}}"],"displayName":"team"}""",
        "patch" => $$"""{"schemas":["{{PatchSchema}}"],"Operations":["""
            + $$"""{"op":"replace","path":"userName","value":"replacement"}]}""",
        "bulk" => $$$"""{"schemas":["{{{BulkSchema}}}"],"Operations":["""
            + $$$"""{"method":"POST","path":"/Users","bulkId":"one","data":{"schemas":"""
            + $$$"""["{{{UserSchema}}}"],"userName":"bulk-user"}}]}""",
        _ => $$"""{"schemas":["{{SearchSchema}}"],"filter":"userName eq \"existing\""}""",
    };

    /// <summary>A forward-only stream, so the client cannot compute a Content-Length and sends chunks.</summary>
    private sealed class UnknownLength : MemoryStream
    {
        /// <summary>A forward-only stream, so the client cannot compute a Content-Length and sends chunks.</summary>
        public UnknownLength(
            byte[] content
        ) : base(content) { }

        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
    }
}
