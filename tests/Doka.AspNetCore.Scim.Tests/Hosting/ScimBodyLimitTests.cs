using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimBodyLimitTests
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
    public async Task Send_BodyOneByteOverTheDefaultLimit_Returns413WithoutWriting(
        string method,
        string path,
        string body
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

        var target = path.Replace("{id}", id, StringComparison.Ordinal);
        var content = Body(body)
            .PadRight(DefaultBodyBytes + 1);

        // Act
        using var response = await host.SendAsync(new HttpMethod(method), target, cancellationToken, content);
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var (usersStatus, users) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);
        var (groupsStatus, groups) = await host.AnswerAsync(HttpMethod.Get, "/Groups", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.OK, usersStatus);
        Assert.Equal(HttpStatusCode.OK, groupsStatus);
        Assert.Equal(DefaultBodyBytes + 1, Encoding.UTF8.GetByteCount(content));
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
    public async Task Send_BodyOfExactlyTheDefaultLimit_IsProcessed(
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

        var content = Body(body)
            .PadRight(DefaultBodyBytes);

        // Act
        using var response = await host.SendAsync(
            new HttpMethod(method),
            path.Replace("{id}", id, StringComparison.Ordinal),
            cancellationToken,
            content);

        // Assert
        Assert.Equal(DefaultBodyBytes, Encoding.UTF8.GetByteCount(content));
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Send_BulkBudgetAboveTheResourceLimit_AcceptsTheBulkBodyAndRefusesTheSameSizeOutsideBulk()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const int bulkBytes = 2 * DefaultBodyBytes;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                BulkOptions = new ScimBulkOptions { MaxPayloadBytes = bulkBytes },
                Capabilities = Capabilities(bulkBytes),
            },
            cancellationToken);

        var bulk = BulkCreate("bulk-user")
            .PadRight(DefaultBodyBytes + 1);

        var single = Body("user")
            .PadRight(DefaultBodyBytes + 1);

        // Act
        using var bulkResponse = await host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, bulk);
        using var singleResponse = await host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, single);

        // Assert
        Assert.Equal(HttpStatusCode.OK, bulkResponse.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, singleResponse.StatusCode);
    }

    [Fact]
    public async Task Send_BulkBudgetBelowTheResourceLimit_RefusesTheBulkBodyAndAcceptsTheSameSizeOutsideBulk()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const int bulkBytes = 1024;
        await using var host = await ScimProviderTestHost.StartAsync(
            new ScimProviderTestPolicy
            {
                BulkOptions = new ScimBulkOptions { MaxPayloadBytes = bulkBytes },
            },
            cancellationToken);

        var bulk = BulkCreate("bulk-user")
            .PadRight(2 * bulkBytes);

        var single = Body("user")
            .PadRight(2 * bulkBytes);

        // Act
        using var bulkResponse = await host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, bulk);
        using var singleResponse = await host.SendAsync(HttpMethod.Post, "/Users", cancellationToken, single);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, bulkResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Created, singleResponse.StatusCode);
    }

    private static string Body(
        string kind
    ) => kind switch
    {
        "user" => $$"""{"schemas":["{{UserSchema}}"],"userName":"replacement"}""",
        "group" => $$"""{"schemas":["{{GroupSchema}}"],"displayName":"team"}""",
        "patch" => $$"""{"schemas":["{{PatchSchema}}"],"Operations":["""
            + $$"""{"op":"replace","path":"userName","value":"replacement"}]}""",
        _ => $$"""{"schemas":["{{SearchSchema}}"],"filter":"userName eq \"existing\""}""",
    };

    private static string BulkCreate(
        string userName
    ) => $$$"""
        {"schemas":["{{{BulkSchema}}}"],"Operations":[{"method":"POST","path":"/Users","bulkId":"one",
        "data":{"schemas":["{{{UserSchema}}}"],"userName":"{{{userName}}}"}}]}
        """;

    private static ScimServiceCapabilities Capabilities(
        int bulkBytes
    ) => new(
        [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer")],
        bulkMaxOperations: 1000,
        bulkMaxPayloadSize: bulkBytes);
}
