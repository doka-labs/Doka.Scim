using Doka.Scim.Discovery;

namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    private const string ListResponseSchema = "urn:ietf:params:scim:api:messages:2.0:ListResponse";

    [Theory]
    [InlineData("Schemas")]
    [InlineData("ResourceTypes")]
    public async Task GetDiscoveryCollection_AuthorizedCaller_ReturnsAListResponseOfEveryVisibleItem(
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync(collection, "enterprise", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            ListResponseSchema,
            Assert
                .Single(
                    body
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        var items = body
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .ToArray();

        Assert.NotEmpty(items);
        Assert.Equal(
            items.Length,
            body
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData("Schemas/urn:ietf:params:scim:schemas:core:2.0:User", "urn:ietf:params:scim:schemas:core:2.0:Schema")]
    [InlineData("ResourceTypes/User", "urn:ietf:params:scim:schemas:core:2.0:ResourceType")]
    public async Task GetDiscoveryItem_AuthorizedCaller_ReturnsTheItemItselfWithoutAListEnvelope(
        string path,
        string itemSchema
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync(path, "enterprise", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            itemSchema,
            Assert
                .Single(
                    body
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.False(body.RootElement.TryGetProperty("Resources", out _));
        Assert.False(body.RootElement.TryGetProperty("totalResults", out _));
    }

    [Fact]
    public async Task GetServiceProviderConfig_AuthorizedCaller_ReturnsTheConfigurationItselfWithoutAListEnvelope()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ServiceProviderConfig", "enterprise", cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            ScimDiscoverySchemas.ServiceProviderConfig.Id,
            Assert
                .Single(
                    body
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.False(body.RootElement.TryGetProperty("Resources", out _));
        Assert.False(body.RootElement.TryGetProperty("totalResults", out _));
    }
}
