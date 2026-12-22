namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>
/// The Scim:Limits section sets the published and enforced Bulk and page limits, and the provider answers an
/// unknown protocol version itself.
/// </summary>
public sealed partial class ReferenceHostTests
{
    [Fact]
    public async Task Get_UnknownVersionSegment_RejectsTheRequestWithAScimError()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        await using var host = await ReferenceHost.StartAsync(this, "migrated");

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "../v99/Users", "reader", cancellationToken);
        using var error = await ReferenceHost.ParseAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            error
                .RootElement
                .GetProperty("schemas")[0]
                .GetString());

        Assert.Equal(
            "400",
            error
                .RootElement
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetServiceProviderConfig_ConfiguredLimits_PublishesThem()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        await using var host = await ReferenceHost.StartAsync(this, "migrated", LimitSettings());

        // Act
        // WHY: The configuration is public; an anonymous caller reads every published limit.
        using var response = await host.Client.GetAsync(
            new Uri("ServiceProviderConfig", UriKind.Relative),
            cancellationToken);

        using var body = await ReferenceHost.ParseAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = body.RootElement;
        Assert.Equal(
            (3, 4096, 2, 2, 1),
            (Number(root, "bulk", "maxOperations"), Number(root, "bulk", "maxPayloadSize"),
                Number(root, "filter", "maxResults"), Number(root, "pagination", "maxPageSize"),
                Number(root, "pagination", "defaultPageSize")));
    }

    [Fact]
    public async Task PostBulk_PayloadAboveTheConfiguredLimit_Returns413()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        await using var host = await ReferenceHost.StartAsync(this, "migrated", LimitSettings());
        var body = $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"POST",
             "bulkId":"a","path":"/Users","data":{"schemas":["{{{ScimIdentitySchemas.User.Id}}}"],
             "userName":"bulk","displayName":"{{{new string('x', 5000)}}}"}}]}
            """;

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "Bulk", "writer", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task GetUsers_CountAboveTheConfiguredMaximumPageSize_IsCappedWithoutACursorAndInvalidWithOne()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        await using var host = await ReferenceHost.StartAsync(this, "migrated", LimitSettings());
        foreach (var name in new[] { "first", "second", "third" })
        {
            using var created = await host.SendAsync(
                HttpMethod.Post,
                "Users",
                "writer",
                $$"""{"schemas":["{{ScimIdentitySchemas.User.Id}}"],"userName":"{{name}}"}""",
                cancellationToken);

            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, "Users?count=2", "reader", cancellationToken);
        using var page = await ReferenceHost.ParseAsync(response, cancellationToken);
        using var above = await host.SendAsync(HttpMethod.Get, "Users?count=3", "reader", cancellationToken);
        using var capped = await ReferenceHost.ParseAsync(above, cancellationToken);
        using var cursor = await host.SendAsync(HttpMethod.Get, "Users?count=3&cursor=", "reader", cancellationToken);
        using var error = await ReferenceHost.ParseAsync(cursor, cancellationToken);

        // Assert
        Assert.Equal(
            (HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.BadRequest),
            (response.StatusCode, above.StatusCode, cursor.StatusCode));

        Assert.Equal(
            (2, 2),
            (page
                .RootElement
                .GetProperty("Resources")
                .GetArrayLength(), capped
                .RootElement
                .GetProperty("Resources")
                .GetArrayLength()));

        Assert.Equal(
            "invalidCount",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    private static int Number(
        JsonElement root,
        string complex,
        string member
    ) => root
        .GetProperty(complex)
        .GetProperty(member)
        .GetInt32();

    private static Dictionary<string, string?> LimitSettings() => new()
    {
        ["Scim:Limits:BulkMaxOperations"] = "3",
        ["Scim:Limits:BulkMaxPayloadBytes"] = "4096",
        ["Scim:Limits:DefaultPageSize"] = "1",
        ["Scim:Limits:MaxPageSize"] = "2",
    };
}
