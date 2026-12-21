namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_CompactStoreAtAMountedCollection_ReturnsTheLocationUnderTheMount(
        bool user
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var compact = await StartCompactStoreAsync(user, cancellationToken);
        await using var host = compact.Host;

        // Act
        using var created = await host.SendAsync(
            compact.Endpoint,
            "all",
            CompactHttpPayload(compact),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var httpId = Assert
            .IsType<JsonNode>((await BodyAsync(created, cancellationToken))["id"], exactMatch: false)
            .GetValue<string>();

        Assert.Equal(new Uri(compact.Policies.ServiceBase, compact.Endpoint + "/" + httpId), created.Headers.Location);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadFromStore_CompactResourceCreatedOverHttp_ReturnsTheStoredFields(
        bool user
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var compact = await StartCompactStoreAsync(user, cancellationToken);
        await using var host = compact.Host;
        var httpId = await CreateCompactOverHttpAsync(compact, cancellationToken);

        // Act
        var read = await ReadCompactFromStoreAsync(compact, compact.Scope, httpId, cancellationToken);

        // Assert
        var stored = Assert.IsType<ScimStoredResource>(read);
        Assert.Equal(
            (httpId, compact.Type.Name, "HTTP profile", "external-http"),
            (stored.Id, stored.ResourceType, stored.DisplayName, stored.ExternalId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReadFromStore_ReadPolicyDenyingDisplayName_MasksOnlyThatField(
        bool user
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var compact = await StartCompactStoreAsync(user, cancellationToken);
        await using var host = compact.Host;
        var httpId = await CreateCompactOverHttpAsync(compact, cancellationToken);
        var grant = compact.Scope.WithReadPolicy((_, path) => path != "displayName");

        // Act
        var read = await ReadCompactFromStoreAsync(compact, grant, httpId, cancellationToken);

        // Assert
        var masked = Assert.IsType<ScimStoredResource>(read);
        Assert.Null(masked.DisplayName);
        Assert.Equal("external-http", masked.ExternalId);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ReadFromStore_GrantDenyingIdOrFromAnotherSource_ReturnsNothing(
        bool user,
        bool otherSource
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var compact = await StartCompactStoreAsync(user, cancellationToken);
        await using var host = compact.Host;
        var httpId = await CreateCompactOverHttpAsync(compact, cancellationToken);
        var grant = otherSource
            ? new ScimProvisioningScope("tenant", "other", "operator", serviceBase: compact.Policies.ServiceBase)
                .WithReferenceCatalog(compact.Catalog)
            : compact.Scope.WithReadPolicy((_, path) => path != "id");

        // Act
        var read = await ReadCompactFromStoreAsync(compact, grant, httpId, cancellationToken);

        // Assert
        Assert.Null(read);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Get_CompactResourceCreatedInTheStore_ReturnsTheStoredFieldsAtTheMountedCollection(
        bool user
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var compact = await StartCompactStoreAsync(user, cancellationToken);
        await using var host = compact.Host;
        var compactId = await CreateCompactInStoreAsync(compact, cancellationToken);
        var path = compact.Endpoint + "/" + compactId;

        // Act
        using var visible = await host.SendAsync(path, "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
        var document = await BodyAsync(visible, cancellationToken);
        Assert.Equal(compactId, (string?)document["id"]);
        Assert.Equal("Compact profile", (string?)document["displayName"]);
        Assert.Equal("external-local", (string?)document["externalId"]);
        Assert.Equal(
            compact.Type.Name,
            (string?)Assert
                .IsType<JsonNode>(document["meta"], exactMatch: false)["resourceType"]);

        Assert.Equal(
            new Uri(compact.Policies.ServiceBase, path).AbsoluteUri,
            (string?)Assert
                .IsType<JsonNode>(document["meta"], exactMatch: false)["location"]);
    }

    [Fact]
    public async Task Get_CompactUserCreatedInTheStore_ReturnsItsUserNameAndInactiveState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var compact = await StartCompactStoreAsync(true, cancellationToken);
        await using var host = compact.Host;
        var compactId = await CreateCompactInStoreAsync(compact, cancellationToken);

        // Act
        using var visible = await host.SendAsync(compact.Endpoint + "/" + compactId, "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
        var document = await BodyAsync(visible, cancellationToken);
        Assert.Equal("compact-user", (string?)document["userName"]);
        Assert.False((bool)Assert.IsType<JsonNode>(document["active"], exactMatch: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Get_CompactResourceWithRestrictedObjectFields_OmitsOnlyTheDeniedField(
        bool user
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var compact = await StartCompactStoreAsync(user, cancellationToken);
        await using var host = compact.Host;
        var compactId = await CreateCompactInStoreAsync(compact, cancellationToken);
        compact.Policies.Restricted.Add(compactId);

        // Act
        using var limited = await host.SendAsync(compact.Endpoint + "/" + compactId, "objectfields", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, limited.StatusCode);
        var filtered = await BodyAsync(limited, cancellationToken);
        Assert.False(filtered.ContainsKey("displayName"));
        Assert.Equal("external-local", (string?)filtered["externalId"]);
    }

    [Theory]
    [InlineData(true, "Users/")]
    [InlineData(false, "Groups/")]
    public async Task Get_CompactResourceAtTheConventionalRoute_ReturnsNotFound(
        bool user,
        string conventionalPrefix
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var compact = await StartCompactStoreAsync(user, cancellationToken);
        await using var host = compact.Host;
        var compactId = await CreateCompactInStoreAsync(compact, cancellationToken);

        // Act
        using var conventional = await host.SendAsync(conventionalPrefix + compactId, "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, conventional.StatusCode);
    }

    private static async Task<CompactStore> StartCompactStoreAsync(
        bool user,
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        var staff = new ScimResourceTypeDefinition("User", "/Staff", ScimIdentitySchemas.User);
        var teams = new ScimResourceTypeDefinition("Group", "/Teams", ScimIdentitySchemas.Group);
        var catalog = new ScimResourceCatalog([staff, teams]);
        await host.StartAsync(
            new SearchHostOptions
            {
                ResourceTypes = [staff, teams],
                BasePath = "/scim/v2",
            },
            cancellationToken);

        var policies = host.App.Services.GetRequiredService<FixturePolicies>();
        policies.ServiceBase = Assert.IsType<Uri>(host.Client.BaseAddress, exactMatch: false);
        var scope = new ScimProvisioningScope("tenant", "source", "operator", serviceBase: policies.ServiceBase)
            .WithReferenceCatalog(catalog);

        var type = user
            ? staff
            : teams;

        return new CompactStore(
            host,
            user,
            type,
            catalog,
            scope,
            policies,
            type.Endpoint.Trim('/'));
    }

    private static JsonObject CompactHttpPayload(
        CompactStore compact
    )
    {
        var payload = new JsonObject
        {
            ["schemas"] = new JsonArray(compact.Type.BaseSchema.Id),
            ["displayName"] = "HTTP profile",
            ["externalId"] = "external-http",
        };

        if (compact.User)
        {
            payload["userName"] = "http-user";
        }

        return payload;
    }

    private static async Task<string> CreateCompactOverHttpAsync(
        CompactStore compact,
        CancellationToken cancellationToken
    )
    {
        using var created = await compact.Host.SendAsync(
            compact.Endpoint,
            "all",
            CompactHttpPayload(compact),
            cancellationToken);

        RequireStatus(created, HttpStatusCode.Created);

        return Assert
            .IsType<JsonNode>((await BodyAsync(created, cancellationToken))["id"], exactMatch: false)
            .GetValue<string>();
    }

    private static async Task<string> CreateCompactInStoreAsync(
        CompactStore compact,
        CancellationToken cancellationToken
    )
    {
        await using var createScope = compact.Host.App.Services.CreateAsyncScope();
        var store = createScope.ServiceProvider.GetRequiredService<IScimResourceStore>();
        var result = compact.User
            ? await store.CreateUserAsync(
                compact.Scope,
                new ScimUserCreate("compact-user", "external-local", "Compact profile", false),
                cancellationToken)
            : await store.CreateGroupAsync(
                compact.Scope,
                new ScimGroupCreate("Compact profile", "external-local"),
                cancellationToken);

        return result.Id;
    }

    private static async Task<ScimStoredResource?> ReadCompactFromStoreAsync(
        CompactStore compact,
        ScimProvisioningScope grant,
        string id,
        CancellationToken cancellationToken
    )
    {
        await using var readScope = compact.Host.App.Services.CreateAsyncScope();
        var store = readScope.ServiceProvider.GetRequiredService<IScimResourceStore>();

        return compact.User
            ? await store.GetUserAsync(grant, id, cancellationToken)
            : await store.GetGroupAsync(grant, id, cancellationToken);
    }

    private sealed record CompactStore(
        ScimSearchHttpTests Host,
        bool User,
        ScimResourceTypeDefinition Type,
        ScimResourceCatalog Catalog,
        ScimProvisioningScope Scope,
        FixturePolicies Policies,
        string Endpoint
    );
}
