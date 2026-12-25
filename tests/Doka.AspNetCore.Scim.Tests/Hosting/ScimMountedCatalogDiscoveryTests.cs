using Doka.Scim.Discovery;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimMountedCatalogDiscoveryTests
{
    private const string CreateUserInBulk = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"first",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bulk-user"}}]}
        """;

    [Fact]
    public async Task GetResourceTypes_HostPassesNoCatalog_ListsResourceTypesOfMappedProvider()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Get, "/ResourceTypes", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["Device", "EndpointApp", "Group", "User"], ResourceIds(list));
        Assert.Equal(
            4,
            list
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task GetResourceTypes_ProviderMappedWithTwoTypesAndHostPassesNoCatalog_ListsTheMappedTypes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group],
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Get, "/ResourceTypes", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["Group", "User"], ResourceIds(list));
    }

    [Fact]
    public async Task GetResourceTypes_HostPassesNarrowerCatalog_ListsOnlyTheHostTypes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { DiscoveryTypes = [ScimIdentityResourceTypes.User] };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Get, "/ResourceTypes", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["User"], ResourceIds(list));
    }

    [Fact]
    public async Task GetResourceTypes_HostPassesEmptyCatalog_ListsNoResourceType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { DiscoveryTypes = [] };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Get, "/ResourceTypes", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(
            0,
            list
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Empty(ResourceIds(list));
    }

    [Fact]
    public async Task GetResourceTypes_HostPassesRegistryWithoutResourceTypes_ListsMappedTypesTheRegistryDescribes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            DiscoveryRegistry = new ScimSchemaRegistry(
            [
                ScimIdentitySchemas.User, ScimIdentitySchemas.EnterpriseUser,
                ScimDiscoverySchemas.Schema, ScimDiscoverySchemas.ResourceType,
                ScimDiscoverySchemas.ServiceProviderConfig,
            ]),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Get, "/ResourceTypes", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["User"], ResourceIds(list));
    }

    [Fact]
    public async Task GetResourceType_HostPassesNoCatalog_ReturnsTheMappedType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (typeStatus, type) = await host.AnswerAsync(HttpMethod.Get, "/ResourceTypes/User", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, typeStatus);
        Assert.Equal(
            "/Users",
            type
                .GetProperty("endpoint")
                .GetString());

        Assert.Equal(
            ScimIdentitySchemas.User.Id,
            type
                .GetProperty("schema")
                .GetString());
    }

    [Fact]
    public async Task GetResourceType_TypeOutsideMappedProviderAndHostPassesNoCatalog_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { MountedTypes = [ScimIdentityResourceTypes.User] };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Get, "/ResourceTypes/Group", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, errorStatus);
        Assert.Equal(
            "404",
            error
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task GetSchemas_ProviderMappedWithUsersAndHostPassesNoCatalog_ListsSchemasOfTheMappedTypes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { MountedTypes = [ScimIdentityResourceTypes.User] };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Get, "/Schemas", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        var ids = ResourceIds(list);
        Assert.Contains(ScimIdentitySchemas.User.Id, ids);
        Assert.Contains(ScimIdentitySchemas.EnterpriseUser.Id, ids);
        Assert.DoesNotContain(ScimIdentitySchemas.Group.Id, ids);
    }

    [Theory]
    [InlineData(false, new string[0])]
    [InlineData(true, new[] { "Group" })]
    public async Task GetSchemas_HostPassesNoCatalog_NamesGroupsAsTargetOnlyWhenMapped(
        bool mapsGroups,
        string[] expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = mapsGroups
                ? [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]
                : [ScimIdentityResourceTypes.User],
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Get, "/Schemas", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        var user = Named(list.GetProperty("Resources"), "id", ScimIdentitySchemas.User.Id);
        var groups = Named(user.GetProperty("attributes"), "name", "groups");
        var reference = Named(groups.GetProperty("subAttributes"), "name", "$ref");
        var targets = reference.TryGetProperty("referenceTypes", out var types)
            ? types
                .EnumerateArray()
                .Select(type => type.GetString())
                .ToArray()
            : [];

        Assert.Equal(expected, targets);
    }

    [Fact]
    public async Task PostBulk_HostPassesNoCatalog_CreatesTheUserThroughTheMappedEndpoint()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (resultStatus, result) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Bulk",
            cancellationToken,
            CreateUserInBulk);

        // Assert
        Assert.Equal(HttpStatusCode.OK, resultStatus);
        var operation = Assert.Single(
            result
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "201",
            operation
                .GetProperty("status")
                .GetString());

        var location = Assert.IsType<string>(
            operation
                .GetProperty("location")
                .GetString(),
            exactMatch: false);

        var serviceBase = ScimProviderTestPolicy.ServiceBase.AbsoluteUri;
        Assert.StartsWith(serviceBase + "/Users/", location, StringComparison.Ordinal);
        var (storedStatus, stored) = await host.AnswerAsync(
            HttpMethod.Get,
            location[serviceBase.Length..],
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, storedStatus);

        Assert.Equal(
            "bulk-user",
            stored
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task PostBulk_HostCatalogOmitsTheTargetType_AnswersTheOperationWith404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { DiscoveryTypes = [ScimIdentityResourceTypes.Group] };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (resultStatus, result) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Bulk",
            cancellationToken,
            CreateUserInBulk);

        // Assert
        Assert.Equal(HttpStatusCode.OK, resultStatus);
        var operation = Assert.Single(
            result
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "404",
            operation
                .GetProperty("status")
                .GetString());
    }

    private static JsonElement Named(
        JsonElement items,
        string member,
        string value
    ) => Assert.Single(
        items.EnumerateArray(),
        item => item
                .GetProperty(member)
                .GetString()
            == value);

    private static string[] ResourceIds(
        JsonElement list
    ) => list
        .GetProperty("Resources")
        .EnumerateArray()
        .Select(resource => Assert.IsType<string>(
            resource
                .GetProperty("id")
                .GetString(),
            exactMatch: false))
        .Order(StringComparer.Ordinal)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
