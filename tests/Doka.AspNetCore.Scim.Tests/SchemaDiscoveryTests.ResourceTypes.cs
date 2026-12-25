namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    [Theory]
    [InlineData("ResourceTypes")]
    [InlineData("ResourceTypes/User")]
    public async Task GetDiscovery_AnonymousCallerOnProtectedEndpoint_Returns401NoStore(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await Client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [InlineData("ServiceProviderConfig")]
    [InlineData("/open/ServiceProviderConfig")]
    public async Task GetConfiguration_AnonymousCallerUnderEveryDiscoveryMapping_ReturnsTheAuthenticationSchemes(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await Client.GetAsync(new Uri(path, UriKind.Relative), cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "oauthbearertoken",
            Assert
                .Single(
                    body
                        .RootElement
                        .GetProperty("authenticationSchemes")
                        .EnumerateArray())
                .GetProperty("type")
                .GetString());
    }

    [Fact]
    public async Task GetResourceType_DescriptionGranted_ReturnsTheSameDescriptionInListAndItem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var list = await GetAsync("ResourceTypes", "accounts", cancellationToken);
        using var listBody = await BodyAsync(list, cancellationToken);
        using var single = await GetAsync("ResourceTypes/User", "accounts", cancellationToken);
        using var singleBody = await BodyAsync(single, cancellationToken);

        // Assert
        var item = Assert.Single(
            listBody
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.True(item.TryGetProperty("description", out var description));
        Assert.True(singleBody.RootElement.TryGetProperty("description", out var direct));
        Assert.Equal(ScimIdentityResourceTypes.User.Description, description.GetString());
        Assert.Equal(description.GetString(), direct.GetString());
    }

    [Fact]
    public async Task GetResourceType_DescriptionDenied_OmitsTheDescriptionInListAndItem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var list = await GetAsync("ResourceTypes", "hidden-description", cancellationToken);
        using var listBody = await BodyAsync(list, cancellationToken);
        using var single = await GetAsync("ResourceTypes/User", "hidden-description", cancellationToken);
        using var singleBody = await BodyAsync(single, cancellationToken);

        // Assert
        var item = Assert.Single(
            listBody
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.False(item.TryGetProperty("description", out _));
        Assert.False(singleBody.RootElement.TryGetProperty("description", out _));
    }

    [Fact]
    public async Task GetResourceType_CustomTypeWithOwnDescription_ReturnsThatDescription()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ResourceTypes/Site", "locations", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(body.RootElement.TryGetProperty("description", out var description));
        Assert.Equal("An office location.", description.GetString());
    }

    [Fact]
    public async Task GetResourceType_CustomTypeWithoutDescription_OmitsTheDescriptionOfItsBaseSchema()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ResourceTypes/Desk", "locations", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(body.RootElement.TryGetProperty("description", out _));
    }

    [Fact]
    public async Task GetResourceTypes_EnterpriseExtensionNotGranted_ListsUserWithoutExtensions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ResourceTypes?count=0&sortBy=name", "accounts", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        var user = Assert.Single(
            body
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal("User", Text(user, "name"));
        Assert.Equal("/Users", Text(user, "endpoint"));
        Assert.False(user.TryGetProperty("schemaExtensions", out _));
    }

    [Fact]
    public async Task GetResourceTypes_EnterpriseExtensionGranted_ListsUserWithTheOptionalExtension()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ResourceTypes?count=0&sortBy=name", "enterprise", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = Assert.Single(
            body
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal("User", Text(user, "name"));
        Assert.Equal("/Users", Text(user, "endpoint"));
        Assert.True(user.TryGetProperty("schemaExtensions", out var extensions));
        var extension = Assert.Single(extensions.EnumerateArray());
        Assert.Equal(ScimIdentitySchemas.EnterpriseUser.Id, Text(extension, "schema"));
        Assert.False(
            extension
                .GetProperty("required")
                .GetBoolean());
    }

    [Theory]
    [InlineData("accounts")]
    [InlineData("enterprise")]
    public async Task GetResourceType_UserType_EqualsItsListEntry(
        string grant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var response = await GetAsync("ResourceTypes?count=0&sortBy=name", grant, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);
        var listed = body
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Single();

        // Act
        using var single = await GetAsync("ResourceTypes/User", grant, cancellationToken);
        using var same = await BodyAsync(single, cancellationToken);

        // Assert
        Assert.Equal(listed.ToString(), same.RootElement.ToString());
    }

    [Fact]
    public async Task GetResourceType_MandatoryMetadataDenied_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ResourceTypes/User", "restricted-metadata", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetResourceTypes_RequiredExtensionDenied_ListsNoResourceType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var list = await GetAsync("ResourceTypes", "required-private", cancellationToken);
        using var body = await BodyAsync(list, cancellationToken);

        // Assert
        Assert.Equal(
            0,
            body
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Empty(
            body
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());
    }

    [Fact]
    public async Task GetResourceType_RequiredExtensionDenied_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var single = await GetAsync("ResourceTypes/Employee", "required-private", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, single.StatusCode);
    }

    [Theory]
    [InlineData("hidden-location", "ResourceTypes/User", null, 200)]
    [InlineData("hidden-location", "ResourceTypes/User", "*", 304)]
    [InlineData("accounts", "ResourceTypes/Hidden", "*", 404)]
    [InlineData("accounts", "ResourceTypes/User", "invalid", 400)]
    public async Task GetResourceType_LocationHiddenOrReadFails_ReturnsNoContentLocation(
        string grant,
        string path,
        string? condition,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendConditionalAsync(HttpMethod.Get, path, grant, condition, cancellationToken);

        // Assert
        Assert.Equal(expected, (int)response.StatusCode);
        Assert.Null(response.Content.Headers.ContentLocation);
    }
}
