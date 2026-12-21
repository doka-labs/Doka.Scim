namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    public static TheoryData<string, string[]> OfficeTypeExtensions => new()
    {
        { "office-schemas", [TestResolver.CustomId + "=True", ScimIdentitySchemas.EnterpriseUser.Id + "=False"] },
        { "office-required-only", [TestResolver.CustomId + "=True"] },
    };

    [Theory]
    [MemberData(nameof(OfficeTypeExtensions))]
    public async Task GetResourceType_OfficeType_AdvertisesItsBaseSchemaAndTheGrantedExtensions(
        string actor,
        string[] expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetAsync("ResourceTypes/office-type", actor, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var type = body.RootElement;
        Assert.Equal("office-type", Text(type, "id"));
        Assert.Equal("Office", Text(type, "name"));
        Assert.Equal("/Offices", Text(type, "endpoint"));
        Assert.Equal(ExampleId, Text(type, "schema"));
        Assert.Equal(
            expected,
            type
                .GetProperty("schemaExtensions")
                .EnumerateArray()
                .Select(item => Text(item, "schema")
                    + "="
                    + item
                        .GetProperty("required")
                        .GetBoolean())
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    [Theory]
    [InlineData("office-schemas", ExampleId)]
    [InlineData("office-schemas", TestResolver.CustomId)]
    [InlineData("office-schemas", "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User")]
    [InlineData("office-required-only", ExampleId)]
    [InlineData("office-required-only", TestResolver.CustomId)]
    public async Task GetSchema_SchemaAdvertisedByTheOfficeType_ReturnsThatSchema(
        string actor,
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var schema = await GetAsync("Schemas/" + Uri.EscapeDataString(id), actor, cancellationToken);
        using var document = await BodyAsync(schema, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, schema.StatusCode);
        Assert.Equal(id, Text(document.RootElement, "id"));
    }

    [Fact]
    public async Task GetSchema_OptionalExtensionNotAdvertisedToTheCaller_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var hidden = await GetAsync(
            "Schemas/" + ScimIdentitySchemas.EnterpriseUser.Id,
            "office-required-only",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Theory]
    [InlineData("East/42", "East%2F42")]
    [InlineData("East%2F42", "East%252F42")]
    public async Task GetResourceTypes_IdsWithSlashAndLiteralEscape_ListsBothUnderDistinctEscapedLocations(
        string id,
        string segment
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var list = await GetAsync("ResourceTypes", "both-floors", cancellationToken);
        using var body = await BodyAsync(list, cancellationToken);

        // Assert
        var resources = body.RootElement.GetProperty("Resources");
        Assert.Equal(2, resources.GetArrayLength());
        var listed = Assert.Single(resources.EnumerateArray(), type => Text(type, "id") == id);
        var address = new Uri(Assert.IsType<string>(Text(listed, "meta", "location"), exactMatch: false));
        Assert.EndsWith("/ResourceTypes/" + segment, address.AbsolutePath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("East/42", "Room")]
    [InlineData("East%2F42", "Annex")]
    public async Task GetResourceType_ListedLocationOfAnEscapedId_ReturnsTheListedDocument(
        string id,
        string name
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (listed, address) = await ReadFloorTypeAsync(id, cancellationToken);

        // Act
        using var fetched = await GetAsync(address.AbsolutePath, "both-floors", cancellationToken);
        using var document = await BodyAsync(fetched, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        Assert.True(JsonElement.DeepEquals(listed, document.RootElement));
        Assert.Equal(name, Text(document.RootElement, "name"));
    }

    [Fact]
    public async Task GetResourceType_SlashIdGrantedToTheRestrictedCaller_ReturnsItWithItsContentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, address) = await ReadFloorTypeAsync("East/42", cancellationToken);

        // Act
        using var restricted = await GetAsync(address.AbsolutePath, "one-floor", cancellationToken);
        using var head = await SendAsync(HttpMethod.Head, address.AbsolutePath, "one-floor", cancellationToken);
        var content = await head.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, restricted.StatusCode);
        Assert.Equal(restricted.StatusCode, head.StatusCode);
        Assert.Equal(address, restricted.Content.Headers.ContentLocation);
        Assert.Equal(restricted.Content.Headers.ContentLocation, head.Content.Headers.ContentLocation);
        Assert.Empty(content);
    }

    [Fact]
    public async Task GetResourceType_LiteralEscapeTwinNotGrantedToTheRestrictedCaller_Returns404WithoutLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, address) = await ReadFloorTypeAsync("East%2F42", cancellationToken);

        // Act
        using var restricted = await GetAsync(address.AbsolutePath, "one-floor", cancellationToken);
        using var head = await SendAsync(HttpMethod.Head, address.AbsolutePath, "one-floor", cancellationToken);
        var content = await head.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, restricted.StatusCode);
        Assert.Equal(restricted.StatusCode, head.StatusCode);
        Assert.Null(restricted.Content.Headers.ContentLocation);
        Assert.Equal(restricted.Content.Headers.ContentLocation, head.Content.Headers.ContentLocation);
        Assert.Empty(content);
    }

    [Theory]
    [InlineData("ResourceTypes", "Office/42?rev#%2F")]
    [InlineData("Schemas", ExampleId)]
    public async Task GetDiscovery_ExplicitRegistry_ListsTheSingleCustomDocumentWithAPlainLocation(
        string collection,
        string id
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var list = await GetAsync(collection, "custom-offices", cancellationToken);
        using var documents = await BodyAsync(list, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(
            1,
            documents
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        var listed = Assert.Single(
            documents
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        var location = new Uri(Assert.IsType<string>(Text(listed, "meta", "location"), exactMatch: false));
        Assert.Equal(id, Text(listed, "id"));
        Assert.Equal("", location.Fragment);
        Assert.Equal("", location.Query);
    }

    [Theory]
    [InlineData("ResourceTypes")]
    [InlineData("Schemas")]
    public async Task GetDiscovery_ListedLocationInExplicitRegistry_ReturnsTheListedCustomDocument(
        string collection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (listed, location) = await ReadCustomOfficeDocumentAsync(collection, cancellationToken);

        // Act
        using var item = await GetAsync(location.AbsolutePath, "custom-offices", cancellationToken);
        using var single = await BodyAsync(item, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, item.StatusCode);
        Assert.Equal(location, item.Content.Headers.ContentLocation);
        Assert.True(JsonElement.DeepEquals(listed, single.RootElement));
    }

    [Fact]
    public async Task GetSchemas_ExplicitRegistry_ListsTheCustomSchemaWithItsAuthorizedAttributes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var (listed, _) = await ReadCustomOfficeDocumentAsync("Schemas", cancellationToken);

        // Assert
        Assert.Equal("Example", Text(listed, "name"));
        Assert.Equal("Host-defined test schema.", Text(listed, "description"));
        var attributes = listed
            .GetProperty("attributes")
            .EnumerateArray()
            .Select(field => Text(field, "name"))
            .ToArray();

        Assert.Contains("state", attributes);
        Assert.DoesNotContain("hidden", attributes);
    }

    [Fact]
    public async Task GetResourceTypes_ExplicitRegistry_ListsTheCustomTypeWithSchemaAndEndpoint()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var (listed, _) = await ReadCustomOfficeDocumentAsync("ResourceTypes", cancellationToken);

        // Assert
        Assert.Equal("Office", Text(listed, "name"));
        Assert.Equal(ExampleId, Text(listed, "schema"));
        Assert.Equal("/Offices", Text(listed, "endpoint"));
    }

    [Fact]
    public async Task GetResourceType_NameOfATypeRegisteredUnderAnotherId_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var byName = await GetAsync("ResourceTypes/Office", "custom-offices", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, byName.StatusCode);
    }

    private async Task<(JsonElement Listed, Uri Address)> ReadFloorTypeAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        using var list = await GetAsync("ResourceTypes", "both-floors", cancellationToken);
        using var body = await BodyAsync(list, cancellationToken);
        var listed = body
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Single(type => Text(type, "id") == id)
            .Clone();

        return (listed, new Uri(Assert.IsType<string>(Text(listed, "meta", "location"), exactMatch: false)));
    }

    private async Task<(JsonElement Listed, Uri Location)> ReadCustomOfficeDocumentAsync(
        string collection,
        CancellationToken cancellationToken
    )
    {
        using var list = await GetAsync(collection, "custom-offices", cancellationToken);
        using var documents = await BodyAsync(list, cancellationToken);
        var listed = documents
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Single()
            .Clone();

        return (listed, new Uri(Assert.IsType<string>(Text(listed, "meta", "location"), exactMatch: false)));
    }
}
