namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string BadgeTypesPrefix = "/badge-types";
    private const string BothBadgeTypes = "badge-both";
    private const string LowerBadgeTypeOnly = "badge-lower";
    private static readonly Uri s_badgeBase = new("https://test.example/badge-types");

    private static readonly ScimSchemaDefinition s_badgeCore = new(
        "urn:example:shared:badge",
        "SharedBadge",
        [new ScimAttributeDefinition("label", ScimAttributeType.Text)]);

    private static readonly ScimResourceTypeDefinition s_capitalBadge =
        new("Badge", "/StaffBadges", s_badgeCore) { Id = "TYPE" };

    private static readonly ScimResourceTypeDefinition s_lowerBadge =
        new("badge", "/EntryPasses", s_badgeCore) { Id = "type" };

    [Fact]
    public async Task GetResourceTypes_CaseDistinctTypes_ListsBothByTheirIds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var list = await SendAsync(
            HttpMethod.Get,
            BadgeTypesPrefix + "/ResourceTypes",
            BothBadgeTypes,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var catalog = await ReadAsync(list, cancellationToken);
        var descriptors = catalog
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .ToDictionary(
                type => Assert.IsType<string>(
                    type
                        .GetProperty("id")
                        .GetString(),
                    exactMatch: false),
                type => type
                    .GetProperty("name")
                    .GetString(),
                StringComparer.Ordinal);

        Assert.Equal(2, descriptors.Count);
        Assert.Equal("Badge", descriptors["TYPE"]);
        Assert.Equal("badge", descriptors["type"]);
    }

    [Theory]
    [InlineData("TYPE")]
    [InlineData("type")]
    public async Task GetResourceType_CaseDistinctType_PublishesItsNameEndpointAndTheSharedSchema(
        string typeId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = CaseBadgeType(typeId);

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            BadgeTypesPrefix + "/ResourceTypes/" + type.Id,
            BothBadgeTypes,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var descriptor = await ReadAsync(discovery, cancellationToken);
        Assert.Equal(
            type.Name,
            descriptor
                .RootElement
                .GetProperty("name")
                .GetString());

        Assert.Equal(
            type.Endpoint,
            descriptor
                .RootElement
                .GetProperty("endpoint")
                .GetString());

        Assert.Equal(
            s_badgeCore.Id,
            descriptor
                .RootElement
                .GetProperty("schema")
                .GetString());
    }

    [Theory]
    [InlineData("TYPE")]
    [InlineData("type")]
    public async Task PostBadge_CaseDistinctType_StoresTheResourceUnderItsOwnType(
        string typeId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var type = CaseBadgeType(typeId);

        // Act
        using var create = await SendAsync(
            HttpMethod.Post,
            BadgeTypesPrefix + type.Endpoint,
            BothBadgeTypes,
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { s_badgeCore.Id },
                    label = type.Name,
                }),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using var receipt = await ReadAsync(create, cancellationToken);
        var id = receipt
            .RootElement
            .GetProperty("id")
            .GetString();

        using var get = await SendAsync(
            HttpMethod.Get,
            BadgeTypesPrefix + type.Endpoint + "/" + id,
            BothBadgeTypes,
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var item = await ReadAsync(get, cancellationToken);
        Assert.Equal(
            type.Name,
            item
                .RootElement
                .GetProperty("label")
                .GetString());

        Assert.Equal(
            type.Name,
            item
                .RootElement
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());
    }

    [Theory]
    [InlineData("TYPE", "badge")]
    [InlineData("type", "Badge")]
    public async Task GetBadge_IdOfTheOtherCaseDistinctType_Returns404(
        string typeId,
        string otherName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var routes = await CreateCaseBadgesAsync(cancellationToken);

        // Act
        using var wrong = await SendAsync(
            HttpMethod.Get,
            BadgeTypesPrefix
            + CaseBadgeType(typeId)
                .Endpoint
            + "/"
            + routes[otherName],
            BothBadgeTypes,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
    }

    [Theory]
    [InlineData(BothBadgeTypes, "Badge badge")]
    [InlineData(LowerBadgeTypeOnly, "badge")]
    public async Task SearchRoot_CaseDistinctTypes_ReturnsOnlyTheGrantedTypes(
        string actor,
        string grantedTypes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var routes = await CreateCaseBadgesAsync(cancellationToken);
        var granted = grantedTypes.Split(' ');

        // Act
        using var root = await SendAsync(HttpMethod.Get, BadgeTypesPrefix + "?startIndex=1", actor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, root.StatusCode);
        using var page = await ReadAsync(root, cancellationToken);
        var hits = page
            .RootElement
            .GetProperty("Resources")
            .EnumerateArray()
            .ToDictionary(
                hit => Assert.IsType<string>(
                    hit
                        .GetProperty("meta")
                        .GetProperty("resourceType")
                        .GetString(),
                    exactMatch: false),
                hit => hit
                    .GetProperty("id")
                    .GetString(),
                StringComparer.Ordinal);

        Assert.Equal(granted.ToDictionary(name => name, name => (string?)routes[name], StringComparer.Ordinal), hits);
    }

    [Fact]
    public async Task GetResourceTypes_CallerGrantedOneType_ListsOnlyThatType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var privateCatalog = await SendAsync(
            HttpMethod.Get,
            BadgeTypesPrefix + "/ResourceTypes",
            LowerBadgeTypeOnly,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, privateCatalog.StatusCode);
        using var permitted = await ReadAsync(privateCatalog, cancellationToken);
        Assert.Equal(
            "type",
            Assert
                .Single(
                    permitted
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task GetResourceType_TypeWithoutAGrant_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var hiddenType = await SendAsync(
            HttpMethod.Get,
            BadgeTypesPrefix + "/ResourceTypes/TYPE",
            LowerBadgeTypeOnly,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hiddenType.StatusCode);
    }

    [Fact]
    public async Task GetBadge_TypeWithoutAGrant_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var routes = await CreateCaseBadgesAsync(cancellationToken);

        // Act
        using var forbidden = await SendAsync(
            HttpMethod.Get,
            BadgeTypesPrefix + s_capitalBadge.Endpoint + "/" + routes["Badge"],
            LowerBadgeTypeOnly,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
    }

    private static ScimResourceTypeDefinition CaseBadgeType(
        string typeId
    ) => typeId == s_capitalBadge.Id
        ? s_capitalBadge
        : s_lowerBadge;

    private async Task<Dictionary<string, string>> CreateCaseBadgesAsync(
        CancellationToken cancellationToken
    )
    {
        var routes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var type in new[] { s_capitalBadge, s_lowerBadge })
        {
            var (id, _) = await CreateResourceAsync(
                BadgeTypesPrefix + type.Endpoint,
                JsonSerializer.Serialize(
                    new
                    {
                        schemas = new[] { s_badgeCore.Id },
                        label = type.Name,
                    }),
                BothBadgeTypes,
                cancellationToken);

            routes.Add(type.Name, id);
        }

        return routes;
    }
}
