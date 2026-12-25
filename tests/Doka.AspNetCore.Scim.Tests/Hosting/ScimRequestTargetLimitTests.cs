using System.IO;
using System.Net.Sockets;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimRequestTargetLimitTests
{
    private const int DefaultTargetBytes = 8000;

    [Theory]
    [InlineData("GET", "/Users")]
    [InlineData("POST", "/Users")]
    [InlineData("GET", "/Users/{id}")]
    [InlineData("PUT", "/Users/{id}")]
    [InlineData("PATCH", "/Users/{id}")]
    [InlineData("DELETE", "/Users/{id}")]
    [InlineData("GET", "/Groups")]
    [InlineData("POST", "/Bulk")]
    [InlineData("GET", "/Me")]
    [InlineData("GET", "/ServiceProviderConfig")]
    [InlineData("GET", "/ResourceTypes")]
    [InlineData("GET", "/Schemas")]
    [InlineData("POST", "/.search")]
    public async Task Send_TargetOneByteOverTheDefaultLimit_Returns414NoStoreScimErrorWithoutEffect(
        string method,
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var existing = await host.CreateUserAsync("existing", cancellationToken);
        var id = Assert.IsType<string>(
            existing
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var target = Target(path.Replace("{id}", id, StringComparison.Ordinal), DefaultTargetBytes + 1);
        const string body = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"changed"}""";

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            target,
            cancellationToken,
            method is "POST" or "PUT" or "PATCH"
                ? body
                : null);

        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var (usersStatus, users) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, usersStatus);
        Assert.Equal(DefaultTargetBytes + 1, Encoding.ASCII.GetByteCount(ScimProviderTestHost.BasePath + target));
        Assert.Equal(HttpStatusCode.RequestUriTooLong, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            "414",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            "The request target exceeds the configured length.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.DoesNotContain("padding=", text, StringComparison.Ordinal);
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
    }

    [Theory]
    [InlineData("GET", "/Users", HttpStatusCode.OK)]
    [InlineData("POST", "/Users", HttpStatusCode.Created)]
    [InlineData("GET", "/Users/{id}", HttpStatusCode.OK)]
    [InlineData("PUT", "/Users/{id}", HttpStatusCode.OK)]
    [InlineData("PATCH", "/Users/{id}", HttpStatusCode.OK)]
    [InlineData("DELETE", "/Users/{id}", HttpStatusCode.NoContent)]
    [InlineData("GET", "/Groups", HttpStatusCode.OK)]
    [InlineData("POST", "/Bulk", HttpStatusCode.OK)]
    [InlineData("GET", "/ServiceProviderConfig", HttpStatusCode.OK)]
    [InlineData("GET", "/ResourceTypes", HttpStatusCode.OK)]
    [InlineData("GET", "/Schemas", HttpStatusCode.OK)]
    [InlineData("POST", "/.search", HttpStatusCode.OK)]
    public async Task Send_TargetOfExactlyTheDefaultLimit_IsProcessed(
        string method,
        string path,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                Capabilities = new ScimServiceCapabilities(
                    [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer")]),
            },
            cancellationToken);

        var id = Assert.IsType<string>(
            (await host.CreateUserAsync("existing", cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);

        var target = Target(path.Replace("{id}", id, StringComparison.Ordinal), DefaultTargetBytes);

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            target,
            cancellationToken,
            Body(method, path));

        // Assert
        Assert.Equal(DefaultTargetBytes, Encoding.ASCII.GetByteCount(ScimProviderTestHost.BasePath + target));
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Send_AbsoluteFormTargetOneByteOverTheDefaultLimit_Returns414()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var status = await SendAbsoluteFormAsync(host, DefaultTargetBytes + 1, cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 414 ", status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_AbsoluteFormTargetOfExactlyTheDefaultLimit_IsProcessed()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var status = await SendAbsoluteFormAsync(host, DefaultTargetBytes, cancellationToken);

        // Assert
        Assert.StartsWith("HTTP/1.1 200 ", status, StringComparison.Ordinal);
    }

    // WHY: HttpClient sends the absolute form only to a proxy, so the request line is written to the socket.
    private static async Task<string?> SendAbsoluteFormAsync(
        ScimProviderTestHost host,
        int totalBytes,
        CancellationToken cancellationToken
    )
    {
        const string authority = "http://local";
        var target = authority + ScimProviderTestHost.BasePath + Target("/Users", totalBytes - authority.Length);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host.Address.Host, host.Address.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(
            Encoding.ASCII.GetBytes(
                $"GET {target} HTTP/1.1\r\nHost: local\r\nAuthorization: Bearer client\r\nConnection: close\r\n\r\n"),
            cancellationToken);

        using var reader = new StreamReader(stream, Encoding.ASCII);

        return await reader.ReadLineAsync(cancellationToken);
    }

    private static string? Body(
        string method,
        string path
    ) => (method, path) switch
    {
        ("POST", "/Users") or ("PUT", _) =>
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"changed"}""",
        ("PATCH", _) => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"userName","value":"changed"}]}""",
        ("POST", "/Bulk") => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
            + """{"method":"POST","path":"/Users","bulkId":"one","data":{"schemas":"""
            + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bulk-user"}}]}""",
        ("POST", "/.search") => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"]}""",
        _ => null,
    };

    private static string Target(
        string path,
        int totalBytes
    )
    {
        var prefix = path + "?padding=";
        var padding = totalBytes - ScimProviderTestHost.BasePath.Length - prefix.Length;

        return prefix + new string('a', padding);
    }
}
