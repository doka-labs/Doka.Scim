namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData("User")]
    [InlineData("Group")]
    public async Task GetResourceTypes_LifecycleMount_ListsBothTypesAtTheirLocation(
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var mount = UseLifecycleServiceBase();

        // Act
        using var catalog = await SendAsync(
            HttpMethod.Get,
            "/lifecycle/ResourceTypes?count=0&sortBy=unknown",
            LifecycleActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
        using var types = await ReadAsync(catalog, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:ListResponse",
            Assert
                .Single(
                    types
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            2,
            types
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        var listedType = FindListedType(types.RootElement, type);
        Assert.Equal(
            new Uri(mount, "ResourceTypes/" + type),
            new Uri(
                Assert.IsType<string>(
                    listedType
                        .GetProperty("meta")
                        .GetProperty("location")
                        .GetString(),
                    exactMatch: false)));
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Group")]
    public async Task GetResourceType_ListedLocation_ReturnsTheListedDescriptor(
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseLifecycleServiceBase();
        var listedType = await ReadListedTypeAsync(type, cancellationToken);
        var location = new Uri(
            Assert.IsType<string>(
                listedType
                    .GetProperty("meta")
                    .GetProperty("location")
                    .GetString(),
                exactMatch: false));

        // Act
        using var description = await SendAsync(
            HttpMethod.Get,
            location.AbsolutePath,
            LifecycleActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, description.StatusCode);
        using var descriptor = await ReadAsync(description, cancellationToken);
        Assert.True(JsonElement.DeepEquals(listedType, descriptor.RootElement));
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Group")]
    public async Task GetSchemas_AdvertisedLocationsOfTheTypeSchemas_ServeTheAdvertisedDocuments(
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseLifecycleServiceBase();
        var listedType = await ReadListedTypeAsync(type, cancellationToken);
        var schemaIds = TypeSchemaIds(listedType);
        using var schemaList = await SendAsync(HttpMethod.Get, "/lifecycle/Schemas", LifecycleActor, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, schemaList.StatusCode);
        using var schemaCatalog = await ReadAsync(schemaList, cancellationToken);
        var advertised = schemaCatalog
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .Where(entry => schemaIds.Contains(
                Assert.IsType<string>(
                    entry
                        .GetProperty("id")
                        .GetString(),
                    exactMatch: false),
                StringComparer.Ordinal))
            .Select(entry => entry.Clone())
            .ToArray();

        RequireOutcome(schemaIds.Length, advertised.Length);

        // Act
        var fetched = new List<(JsonElement Advertised, Uri Address, HttpResponseMessage Response)>();
        foreach (var document in advertised)
        {
            var address = new Uri(
                Assert.IsType<string>(
                    document
                        .GetProperty("meta")
                        .GetProperty("location")
                        .GetString(),
                    exactMatch: false));

            fetched.Add(
                (document, address,
                    await SendAsync(HttpMethod.Get, address.AbsolutePath, LifecycleActor, cancellationToken)));
        }

        // Assert
        foreach (var (document, address, response) in fetched)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(address, response.Content.Headers.ContentLocation);
                using var served = await ReadAsync(response, cancellationToken);
                Assert.True(JsonElement.DeepEquals(document, served.RootElement));
            }
        }
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Group")]
    public async Task GetResourceTypes_IdentityType_PublishesItsPluralCollectionEndpoint(
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseLifecycleServiceBase();

        // Act
        using var catalog = await SendAsync(
            HttpMethod.Get,
            "/lifecycle/ResourceTypes?count=0&sortBy=unknown",
            LifecycleActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, catalog.StatusCode);
        using var types = await ReadAsync(catalog, cancellationToken);
        var listedType = FindListedType(types.RootElement, type);
        Assert.Equal(
            "/" + type + "s",
            listedType
                .GetProperty("endpoint")
                .GetString());
    }

    [Theory]
    [InlineData("User", "userName")]
    [InlineData("Group", "displayName")]
    public async Task PostDiscoveredCollection_NewResource_ReturnsItsTypeAtTheDiscoveredLocation(
        string type,
        string required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var mount = UseLifecycleServiceBase();
        var (schema, collection) = await DiscoverLifecycleCollectionAsync(type, cancellationToken);

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            collection,
            LifecycleActor,
            LifecycleBody(schema, required, "initial"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var original = await ReadAsync(created, cancellationToken);
        var id = Assert.IsType<string>(
            original
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        Assert.Equal(
            type,
            original
                .RootElement
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());

        Assert.Equal(new Uri(mount, collection + "/" + Uri.EscapeDataString(id)), created.Headers.Location);
        Assert.Equal(
            Assert.IsType<Uri>(created.Headers.Location, exactMatch: false)
                .AbsoluteUri,
            original
                .RootElement
                .GetProperty("meta")
                .GetProperty("location")
                .GetString());
    }

    // WHY: Replacing, patching, listing and deleting one resource through the discovered endpoint is one sequence; the
    // contract is that each step addresses the same server-assigned identity at the discovered location.
    [Theory]
    [InlineData("User", "userName")]
    [InlineData("Group", "displayName")]
    public async Task DiscoveredCollection_ReplacePatchListDelete_KeepsOneIdentityAtTheDiscoveredLocation(
        string type,
        string required
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseLifecycleServiceBase();
        var (schema, collection) = await DiscoverLifecycleCollectionAsync(type, cancellationToken);
        var (id, _) = await CreateResourceAsync(
            collection,
            LifecycleBody(schema, required, "initial"),
            LifecycleActor,
            cancellationToken);

        var path = collection + "/" + Uri.EscapeDataString(id);
        const string patch = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"add","path":"externalId","value":"reference-01"}]}
            """;

        // Act
        using var replaced = await SendAsync(
            HttpMethod.Put,
            path,
            LifecycleActor,
            LifecycleBody(schema, required, "replacement"),
            cancellationToken);

        using var changed = await SendAsync(HttpMethod.Patch, path, LifecycleActor, patch, cancellationToken);
        using var read = await SendAsync(HttpMethod.Get, path, LifecycleActor, cancellationToken);
        using var listed = await SendAsync(
            HttpMethod.Get,
            collection + "?startIndex=1",
            LifecycleActor,
            cancellationToken);

        using var removed = await SendAsync(HttpMethod.Delete, path, LifecycleActor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        using var state = await ReadAsync(replaced, cancellationToken);
        Assert.Equal(
            id,
            state
                .RootElement
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "replacement",
            state
                .RootElement
                .GetProperty(required)
                .GetString());

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var stored = await ReadAsync(read, cancellationToken);
        Assert.Equal(
            "replacement",
            stored
                .RootElement
                .GetProperty(required)
                .GetString());

        Assert.Equal(
            "reference-01",
            stored
                .RootElement
                .GetProperty("externalId")
                .GetString());

        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        using var page = await ReadAsync(listed, cancellationToken);
        Assert.Equal(
            id,
            Assert
                .Single(
                    page
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Empty(await removed.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    private async Task<(string Schema, string Collection)> DiscoverLifecycleCollectionAsync(
        string type,
        CancellationToken cancellationToken
    )
    {
        var listedType = await ReadListedTypeAsync(type, cancellationToken);

        return (Assert.IsType<string>(
                listedType
                    .GetProperty("schema")
                    .GetString(),
                exactMatch: false), "/lifecycle"
            + listedType
                .GetProperty("endpoint")
                .GetString());
    }

    [Theory]
    [InlineData("User", "userName", true)]
    [InlineData("User", "userName", false)]
    [InlineData("Group", "displayName", true)]
    [InlineData("Group", "displayName", false)]
    public async Task PutResource_DeletedOrNeverIssuedId_Returns404WithoutCreating(
        string type,
        string required,
        bool deleted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UseLifecycleServiceBase();
        var listedType = await ReadListedTypeAsync(type, cancellationToken);
        var schema = Assert.IsType<string>(
            listedType
                .GetProperty("schema")
                .GetString(),
            exactMatch: false);

        var collection = "/lifecycle"
            + listedType
                .GetProperty("endpoint")
                .GetString();

        var target = collection + "/never-issued-id";
        if (deleted)
        {
            using var created = await SendAsync(
                HttpMethod.Post,
                collection,
                LifecycleActor,
                LifecycleBody(schema, required, "initial"),
                cancellationToken);

            using var original = await ReadAsync(created, cancellationToken);
            target = collection
                + "/"
                + Uri.EscapeDataString(
                    Assert.IsType<string>(
                        original
                            .RootElement
                            .GetProperty("id")
                            .GetString(),
                        exactMatch: false));

            using var removed = await SendAsync(HttpMethod.Delete, target, LifecycleActor, cancellationToken);
            RequireOutcome(HttpStatusCode.NoContent, removed.StatusCode);
        }

        // Act
        using var attempted = await SendAsync(
            HttpMethod.Put,
            target,
            LifecycleActor,
            LifecycleBody(schema, required, "recreated"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, attempted.StatusCode);
        using var error = await ReadAsync(attempted, cancellationToken);
        Assert.Equal(
            "404",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        using var missing = await SendAsync(HttpMethod.Get, target, LifecycleActor, cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        // WHY: The provider assigns the id of a creation, so a PUT that created a resource would leave it under
        // another id; the collection proves that nothing was created at all (RFC 7644 section 3.5.1).
        using var listed = await SendAsync(HttpMethod.Get, collection + "?count=0", LifecycleActor, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, listed.StatusCode);
        using var page = await ReadAsync(listed, cancellationToken);
        Assert.Equal(
            0,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    private Uri UseLifecycleServiceBase()
    {
        var mount = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), "/lifecycle/");
        App.Services.GetRequiredService<Access>()
            .ServiceBase = mount;

        return mount;
    }

    private async Task<JsonElement> ReadListedTypeAsync(
        string type,
        CancellationToken cancellationToken
    )
    {
        using var catalog = await SendAsync(
            HttpMethod.Get,
            "/lifecycle/ResourceTypes?count=0&sortBy=unknown",
            LifecycleActor,
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, catalog.StatusCode);
        using var types = await ReadAsync(catalog, cancellationToken);

        return FindListedType(types.RootElement, type)
            .Clone();
    }

    private static JsonElement FindListedType(
        JsonElement list,
        string type
    ) => list
        .GetProperty("Resources")
        .EnumerateArray()
        .Single(entry => entry
            .GetProperty("name")
            .ValueEquals(type));

    private static string[] TypeSchemaIds(
        JsonElement descriptor
    )
    {
        var extensions = descriptor.TryGetProperty("schemaExtensions", out var items)
            ? items
                .EnumerateArray()
                .Select(entry => Assert.IsType<string>(
                    entry
                        .GetProperty("schema")
                        .GetString(),
                    exactMatch: false))
            : [];

        return extensions
            .Prepend(
                Assert.IsType<string>(
                    descriptor
                        .GetProperty("schema")
                        .GetString(),
                    exactMatch: false))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static string LifecycleBody(
        string schema,
        string required,
        string name
    ) => JsonSerializer.Serialize(
        new Dictionary<string, object>
        {
            ["schemas"] = new[] { schema },
            [required] = name,
        });
}
