namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Fact]
    public async Task GetResourceTypes_CustomMount_PublishesTheAssetEndpointWithItsExtensions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var types = await SendAsync(HttpMethod.Get, "/custom/ResourceTypes", "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, types.StatusCode);
        using var catalog = await ReadAsync(types, cancellationToken);
        var descriptor = Assert.Single(
            catalog
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            "/Assets",
            descriptor
                .GetProperty("endpoint")
                .GetString());

        Assert.Equal(
            s_assetFields.Id,
            descriptor
                .GetProperty("schema")
                .GetString());

        Assert.Equal(
            new[] { s_details.Id, s_office.Id }.Order(StringComparer.Ordinal),
            descriptor
                .GetProperty("schemaExtensions")
                .EnumerateArray()
                .Select(item => Assert.IsType<string>(
                    item
                        .GetProperty("schema")
                        .GetString(),
                    exactMatch: false))
                .Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("urn:example:asset")]
    [InlineData("urn:example:asset:details")]
    [InlineData("https://schemas.example/office%2Ffloor")]
    public async Task GetCustomSchema_SchemaOfTheAssetType_ReturnsIt(
        string schemaId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = "/custom/Schemas/" + Uri.EscapeDataString(schemaId);

        // Act
        using var fetched = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var schema = await ReadAsync(fetched, cancellationToken);
        Assert.Equal(
            schemaId,
            schema
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task PostCustomResource_PublishedEndpointWithExtension_ReturnsTheDescriptorResourceType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "source-a",
            DetailedAssetInput(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var saved = await ReadAsync(created, cancellationToken);
        Assert.Equal(
            "Asset",
            saved
                .RootElement
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());
    }

    [Theory]
    [InlineData("source-a", true, 2)]
    [InlineData("restricted", false, 1)]
    public async Task GetCustomResource_ExtensionReadGrant_ReturnsTheExtensionOnlyWhenReadable(
        string caller,
        bool full,
        int schemas
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateDetailedAssetAsync(cancellationToken);

        // Act
        using var get = await SendAsync(HttpMethod.Get, path, caller, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var document = await ReadAsync(get, cancellationToken);
        var ids = document
            .RootElement
            .GetProperty("schemas")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();

        Assert.Equal(schemas, ids.Length);

        Assert.Contains(s_assetFields.Id, ids);
        Assert.Equal(full, ids.Contains(s_details.Id, StringComparer.Ordinal));
        Assert.Equal(full, document.RootElement.TryGetProperty(s_details.Id, out var fields));
        Assert.True(
            !full
            || fields
                .GetProperty("colour")
                .GetString()
            == "red");

        Assert.Equal(
            "visible",
            document
                .RootElement
                .GetProperty("label")
                .GetString());
    }

    [Theory]
    [InlineData("source-a", true)]
    [InlineData("restricted", false)]
    public async Task GetResourceType_ExtensionReadGrant_AdvertisesTheExtensionOnlyWhenReadable(
        string caller,
        bool full
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var description = await SendAsync(
            HttpMethod.Get,
            "/custom/ResourceTypes/Asset",
            caller,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, description.StatusCode);
        using var type = await ReadAsync(description, cancellationToken);
        var advertised = type
            .RootElement
            .GetProperty("schemaExtensions")
            .EnumerateArray()
            .Select(item => item
                .GetProperty("schema")
                .GetString())
            .ToArray();

        Assert.Contains(s_office.Id, advertised);
        Assert.Equal(full, advertised.Contains(s_details.Id, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("source-a", true)]
    [InlineData("restricted", false)]
    public async Task GetSchemas_ExtensionReadGrant_ListsTheExtensionOnlyWhenReadable(
        string caller,
        bool full
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var schemas = await SendAsync(HttpMethod.Get, "/custom/Schemas", caller, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, schemas.StatusCode);
        using var registry = await ReadAsync(schemas, cancellationToken);
        var discoverable = registry
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Select(item => item
                .GetProperty("id")
                .GetString())
            .ToArray();

        Assert.Contains(s_assetFields.Id, discoverable);
        Assert.Contains(s_office.Id, discoverable);
        Assert.Equal(full, discoverable.Contains(s_details.Id, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("source-a", true)]
    [InlineData("restricted", false)]
    public async Task GetCustomResource_SelectingAnExtensionField_ProjectsTheExtensionOnlyWhenReadable(
        string caller,
        bool full
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateDetailedAssetAsync(cancellationToken);
        var selected = Uri.EscapeDataString("label," + s_details.Id + ":colour");

        // Act
        using var projection = await SendAsync(
            HttpMethod.Get,
            path + "?attributes=" + selected,
            caller,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, projection.StatusCode);
        using var projected = await ReadAsync(projection, cancellationToken);
        Assert.Equal(full, projected.RootElement.TryGetProperty(s_details.Id, out _));
        Assert.Equal(
            full,
            projected
                .RootElement
                .GetProperty("schemas")
                .EnumerateArray()
                .Any(item => item.ValueEquals(s_details.Id)));
    }

    private static string DetailedAssetInput() => JsonSerializer.Serialize(
        new Dictionary<string, object>
        {
            ["schemas"] = new[] { s_assetFields.Id, s_details.Id },
            ["label"] = "visible",
            [s_details.Id] = new { colour = "red" },
        });

    private async Task<string> CreateDetailedAssetAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "source-a",
            DetailedAssetInput(),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var saved = await ReadAsync(created, cancellationToken);

        return "/custom/Assets/"
            + saved
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    [Fact]
    public async Task GetResourceType_CallerSeesTheMountedDescriptor_ReturnsTheType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var type = await SendAsync(
            HttpMethod.Get,
            "/custom/ResourceTypes/Asset",
            "matching-catalog",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, type.StatusCode);
    }

    [Theory]
    [InlineData("different-type")]
    [InlineData("different-schema")]
    public async Task GetResourceType_CallerSeesAnotherDescriptor_Returns404(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var type = await SendAsync(HttpMethod.Get, "/custom/ResourceTypes/Asset", actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, type.StatusCode);
    }

    [Theory]
    [InlineData("matching-catalog")]
    [InlineData("different-type")]
    public async Task GetCustomSchema_CallerSeesTheMountedDescriptor_ReturnsTheSchema(
        string actor
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var schema = await SendAsync(
            HttpMethod.Get,
            "/custom/Schemas/" + s_assetFields.Id,
            actor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, schema.StatusCode);
    }

    [Fact]
    public async Task GetCustomSchema_CallerSeesAnotherDescriptor_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var schema = await SendAsync(
            HttpMethod.Get,
            "/custom/Schemas/" + s_assetFields.Id,
            "different-schema",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, schema.StatusCode);
    }

    [Fact]
    public async Task GetCustomResource_ExtensionValueOfTheOwnSource_ReturnsTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateRexAsync(cancellationToken);

        // Act
        using var get = await SendAsync(HttpMethod.Get, "/custom/Assets/" + id, "source-a", cancellationToken);

        // Assert
        using var value = await ReadAsync(get, cancellationToken);
        Assert.Equal(
            "red",
            value
                .RootElement
                .GetProperty(s_details.Id)
                .GetProperty("colour")
                .GetString());
    }

    [Fact]
    public async Task GetCustomResource_ResourceOfAnotherSource_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateRexAsync(cancellationToken);

        // Act
        using var hidden = await SendAsync(HttpMethod.Get, "/custom/Assets/" + id, "source-b", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Fact]
    public async Task GetCustomSchema_CallerWithTheExtensionRight_ReturnsTheExtension()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var schema = await SendAsync(
            HttpMethod.Get,
            "/custom/Schemas/" + s_details.Id,
            "source-a",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, schema.StatusCode);
    }

    [Fact]
    public async Task GetCustomSchema_CallerWithoutTheExtensionRight_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var schema = await SendAsync(
            HttpMethod.Get,
            "/custom/Schemas/" + s_details.Id,
            "restricted",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, schema.StatusCode);
    }

    [Fact]
    public async Task GetResourceTypes_CustomMount_PublishesOnlyTheAssetTypeWithTwoOptionalExtensions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var resources = await SendAsync(HttpMethod.Get, "/custom/ResourceTypes", "source-a", cancellationToken);

        // Assert
        using var resourceList = await ReadAsync(resources, cancellationToken);
        var only = Assert.Single(
            resourceList
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            "Asset",
            only
                .GetProperty("name")
                .GetString());

        Assert.Equal(
            s_asset.Endpoint,
            only
                .GetProperty("endpoint")
                .GetString());

        Assert.Equal(
            s_assetFields.Id,
            only
                .GetProperty("schema")
                .GetString());

        var extensions = only
            .GetProperty("schemaExtensions")
            .EnumerateArray()
            .ToDictionary(item => Assert.IsType<string>(
                item
                    .GetProperty("schema")
                    .GetString(),
                exactMatch: false));

        Assert.Equal(2, extensions.Count);
        Assert.False(
            extensions[s_details.Id]
                .GetProperty("required")
                .GetBoolean());

        Assert.False(
            extensions[s_office.Id]
                .GetProperty("required")
                .GetBoolean());
    }

    [Fact]
    public async Task GetCustomSchema_SchemaNotMountedOnTheEndpoint_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var unpublishedSchema = await SendAsync(
            HttpMethod.Get,
            "/custom/Schemas/" + ScimIdentitySchemas.User.Id,
            "source-a",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, unpublishedSchema.StatusCode);
    }

    [Fact]
    public async Task PostBulk_MountedAndUnmountedEndpoints_CreatesOnlyTheMountedResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string packet = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Assets","bulkId":"mounted","data":{"schemas":["urn:example:asset"],
            "label":"Barney"}},
            {"method":"POST","path":"/Users","bulkId":"not-mounted",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"must-not-exist"}}]}
            """;

        // Act
        using var bulk = await SendAsync(HttpMethod.Post, "/custom/Bulk", "source-a", packet, cancellationToken);

        // Assert
        using var response = await ReadAsync(bulk, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        var results = response.RootElement.GetProperty("Operations");
        Assert.Equal(
            "201",
            results[0]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "404",
            results[1]
                .GetProperty("status")
                .GetString());

        using var dbScope = App.Services.CreateScope();
        Assert.Empty(
            await dbScope
                .ServiceProvider
                .GetRequiredService<HostContext>()
                .Set<ScimUser>()
                .ToListAsync(cancellationToken));
    }

    private async Task<string> CreateRexAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "/custom/Assets",
            "source-a",
            """
            {"schemas":["urn:example:asset","urn:example:asset:details"],"label":"Rex",
            "urn:example:asset:details":{"colour":"red"}}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var first = await ReadAsync(created, cancellationToken);

        return Assert.IsType<string>(
            first
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }
}
