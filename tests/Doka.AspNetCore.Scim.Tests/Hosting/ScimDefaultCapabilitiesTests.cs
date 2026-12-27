using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimDefaultCapabilitiesTests
{
    private const int DefaultBulkOperations = 1000;
    private const int DefaultBulkBytes = 10485760;

    private const string RenameAlice = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"displayName","value":"Renamed"}]}
        """;

    private const string FilterBob = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"filter":"userName eq \"bob\""}
        """;

    private const string PasswordText = "Fd7#correct-horse-battery-staple-42";

    private static readonly string[] s_functions = ["patch", "bulk", "filter", "sort", "changePassword", "etag"];

    [Fact]
    public async Task PatchUser_CapabilitiesNameOnlyAuthenticationSchemes_ReplacesTheAttribute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);
        var id = Id(await host.CreateUserAsync("alice", cancellationToken));

        // Act
        var (userStatus, user) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            RenameAlice);

        // Assert
        Assert.Equal(HttpStatusCode.OK, userStatus);
        Assert.Equal(
            "Renamed",
            user
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task PostBulk_PatchOperationAndCapabilitiesNameOnlyAuthenticationSchemes_ReplacesTheAttribute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);
        var id = Id(await host.CreateUserAsync("alice", cancellationToken));
        var request = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"PATCH","path":"/Users/{{id}}","data":{{RenameAlice}}}]}
            """;

        // Act
        var (resultStatus, result) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, resultStatus);
        Assert.Equal(["200"], OperationStatuses(result));
    }

    [Fact]
    public async Task GetUsers_FilterAndCapabilitiesNameOnlyAuthenticationSchemes_ReturnsTheMatchingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithUsersAsync(SchemesOnly(), cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22bob%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["bob"], UserNames(list));
    }

    [Fact]
    public async Task PostCollectionSearch_FilterAndCapabilitiesNameOnlyAuthenticationSchemes_ReturnsTheMatchingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithUsersAsync(SchemesOnly(), cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search",
            cancellationToken,
            FilterBob);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["bob"], UserNames(list));
    }

    [Fact]
    public async Task PostRootSearch_FilterAndCapabilitiesNameOnlyAuthenticationSchemes_ReturnsTheMatchingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group],
            Capabilities = AuthenticationSchemesOnly(),
        };

        await using var host = await StartWithUsersAsync(policy, cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(HttpMethod.Post, "/.search", cancellationToken, FilterBob);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["bob"], UserNames(list));
    }

    [Fact]
    public async Task GetUsers_SortAndCapabilitiesNameOnlyAuthenticationSchemes_OrdersTheInventory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWithUsersAsync(SchemesOnly(), cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?sortBy=userName&sortOrder=descending&startIndex=1",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(["carol", "bob", "alice"], UserNames(list));
    }

    [Fact]
    public async Task PostBulk_DefaultOperationLimitAndCapabilitiesNameOnlyAuthenticationSchemes_CreatesEveryUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);
        var request = Creates(DefaultBulkOperations);

        // Act
        var (resultStatus, result) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, resultStatus);
        Assert.Equal(Enumerable.Repeat("201", DefaultBulkOperations), OperationStatuses(result));
    }

    [Fact]
    public async Task PostBulk_OneOperationOverTheDefaultLimit_Returns413WithoutWriting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);
        var request = Creates(DefaultBulkOperations + 1);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, request);

        var (usersStatus, users) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, errorStatus);
        Assert.Equal(HttpStatusCode.OK, usersStatus);
        AssertError(error, "413");
        Assert.Contains(
            "1000 operations",
            error
                .GetProperty("detail")
                .GetString(),
            StringComparison.Ordinal);

        Assert.Equal(
            0,
            users
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task PostBulk_PayloadOfTheDefaultByteLimit_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);
        var request = PaddedCreate(DefaultBulkBytes);

        // Act
        var (resultStatus, result) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, resultStatus);
        Assert.Equal(["201"], OperationStatuses(result));
    }

    [Fact]
    public async Task PostBulk_PayloadOneByteOverTheDefaultByteLimit_Returns413WithoutWriting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);
        var request = PaddedCreate(DefaultBulkBytes + 1);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, request);

        var (usersStatus, users) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, errorStatus);
        Assert.Equal(HttpStatusCode.OK, usersStatus);
        AssertError(error, "413");
        Assert.Contains(
            "10485760 bytes",
            error
                .GetProperty("detail")
                .GetString(),
            StringComparison.Ordinal);

        Assert.Equal(
            0,
            users
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task
        PostBulk_HostBulkOptionsAndCapabilitiesNameOnlyAuthenticationSchemes_AcceptsTheHostOperationLimit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(HostLimitOfThree(), cancellationToken);

        // Act
        var (resultStatus, result) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, Creates(3));

        // Assert
        Assert.Equal(HttpStatusCode.OK, resultStatus);
        Assert.Equal(["201", "201", "201"], OperationStatuses(result));
    }

    [Fact]
    public async Task PostBulk_OneOperationOverTheHostBulkOptions_Returns413()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(HostLimitOfThree(), cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, Creates(4));

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, errorStatus);
        AssertError(error, "413");
        Assert.Contains(
            "3 operations",
            error
                .GetProperty("detail")
                .GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task
        GetServiceProviderConfig_HostBulkOptionsAndCapabilitiesNameOnlyAuthenticationSchemes_PublishesTheHostLimits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(HostLimitOfThree(), cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        var bulk = configuration.GetProperty("bulk");
        Assert.True(
            bulk
                .GetProperty("supported")
                .GetBoolean());

        Assert.Equal(
            3,
            bulk
                .GetProperty("maxOperations")
                .GetInt32());

        Assert.Equal(
            4096,
            bulk
                .GetProperty("maxPayloadSize")
                .GetInt32());
    }

    [Fact]
    public async Task PostUser_PasswordAndCapabilitiesNameOnlyAuthenticationSchemes_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);

        // Act
        var user = await host.CreateUserAsync("alice", cancellationToken, $$""","password":"{{PasswordText}}" """);

        // Assert
        Assert.Equal(
            "alice",
            user
                .GetProperty("userName")
                .GetString());
    }

    [Fact]
    public async Task PatchUser_PasswordAndCapabilitiesNameOnlyAuthenticationSchemes_AcceptsTheAssignment()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);
        var id = Id(await host.CreateUserAsync("alice", cancellationToken));
        var request = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
            "Operations":[{"op":"replace","path":"password","value":"{{PasswordText}}"}]}
            """;

        // Act
        using var response = await host.SendAsync(HttpMethod.Patch, "/Users/" + id, cancellationToken, request);

        // Assert
        Assert.True(response.IsSuccessStatusCode, $"Received HTTP {(int)response.StatusCode}.");
    }

    [Fact]
    public async Task PostBulk_UserPasswordAndCapabilitiesNameOnlyAuthenticationSchemes_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);
        const string request = $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"POST","path":"/Users","bulkId":"first","data":
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice",
            "password":"{{{PasswordText}}}"}}]}
            """;

        // Act
        var (resultStatus, result) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, resultStatus);
        Assert.Equal(["201"], OperationStatuses(result));
    }

    [Fact]
    public async Task
        GetServiceProviderConfig_CapabilitiesNameOnlyAuthenticationSchemes_PublishesEveryFunctionAsSupported()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.Equal(s_functions, SupportedFunctions(configuration));

        Assert.Equal(
            DefaultBulkOperations,
            configuration
                .GetProperty("bulk")
                .GetProperty("maxOperations")
                .GetInt32());

        Assert.Equal(
            DefaultBulkBytes,
            configuration
                .GetProperty("bulk")
                .GetProperty("maxPayloadSize")
                .GetInt32());

        Assert.Equal(
            1000,
            configuration
                .GetProperty("filter")
                .GetProperty("maxResults")
                .GetInt32());

        Assert.True(
            configuration
                .GetProperty("pagination")
                .GetProperty("cursor")
                .GetBoolean());

        Assert.True(
            configuration
                .GetProperty("pagination")
                .GetProperty("index")
                .GetBoolean());

        Assert.Equal(
            "oauthbearertoken",
            Assert
                .Single(
                    configuration
                        .GetProperty("authenticationSchemes")
                        .EnumerateArray())
                .GetProperty("type")
                .GetString());
    }

    [Fact]
    public async Task GetServiceProviderConfig_AnonymousCallerAndNamedAuthenticationSchemes_PublishesEveryFunction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(SchemesOnly(), cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken,
            authenticated: false);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(s_functions, SupportedFunctions(body.RootElement));
    }

    [Fact]
    public async Task GetServiceProviderConfig_StandaloneDiscoveryAndNamedAuthenticationSchemes_PublishesEveryFunction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Mapping = ScimTestMapping.Discovery,
            Capabilities = AuthenticationSchemesOnly(),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.Equal(
            ["patch", "bulk", "changePassword", "etag"],
            SupportedFunctions(configuration)
                .Except(["filter", "sort"]));

        Assert.Equal(
            DefaultBulkOperations,
            configuration
                .GetProperty("bulk")
                .GetProperty("maxOperations")
                .GetInt32());

        Assert.Equal(
            DefaultBulkBytes,
            configuration
                .GetProperty("bulk")
                .GetProperty("maxPayloadSize")
                .GetInt32());
    }

    [Fact]
    public async Task GetServiceProviderConfig_NoSearchableCollection_PublishesTheServiceMaximumAsFilterMaxResults()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = SchemesOnly();
        policy.DeniedOperations.Add(ScimProvisioningOperation.Search);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        var filter = configuration.GetProperty("filter");
        Assert.False(
            filter
                .GetProperty("supported")
                .GetBoolean());

        Assert.Equal(
            1000,
            filter
                .GetProperty("maxResults")
                .GetInt32());
    }

    [Fact]
    public async Task
        GetServiceProviderConfig_NoSearchableCollectionAndHostPageBound_PublishesTheHostBoundAsFilterMaxResults()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = new ScimServiceCapabilities([Bearer()], maxPageSize: 250),
        };

        policy.DeniedOperations.Add(ScimProvisioningOperation.Search);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.Equal(
            250,
            configuration
                .GetProperty("filter")
                .GetProperty("maxResults")
                .GetInt32());
    }

    [Fact]
    public async Task
        GetServiceProviderConfig_DiscoveryBesideResourceRoutesWithEtagDeclaredUnsupported_PublishesTheServedEtag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Mapping = ScimTestMapping.DiscoveryAndResources,
            Capabilities = new ScimServiceCapabilities([Bearer()], etag: false),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = Id(await host.CreateUserAsync("alice", cancellationToken));

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        using var item = await host.SendAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.NotNull(item.Headers.ETag);
        Assert.True(
            configuration
                .GetProperty("etag")
                .GetProperty("supported")
                .GetBoolean());
    }

    [Fact]
    public async Task
        GetServiceProviderConfig_DiscoveryWithoutResourceRoutesWithEtagDeclaredUnsupported_PublishesNoEtag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Mapping = ScimTestMapping.Discovery,
            Capabilities = new ScimServiceCapabilities([Bearer()], etag: false),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.False(
            configuration
                .GetProperty("etag")
                .GetProperty("supported")
                .GetBoolean());
    }

    private static ScimAuthenticationScheme Bearer() => new("oauthbearertoken", "Bearer", "Test bearer token.");

    private static ScimServiceCapabilities AuthenticationSchemesOnly() => new([Bearer()]);

    private static ScimProviderTestPolicy SchemesOnly() => new() { Capabilities = AuthenticationSchemesOnly() };

    private static ScimProviderTestPolicy HostLimitOfThree() => new()
    {
        Capabilities = AuthenticationSchemesOnly(),
        BulkOptions = new ScimBulkOptions
        {
            MaxOperations = 3,
            MaxPayloadBytes = 4096,
        },
    };

    private static async Task<ScimProviderTestHost> StartWithUsersAsync(
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken
    )
    {
        var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await host.CreateUserAsync("alice", cancellationToken);
        await host.CreateUserAsync("bob", cancellationToken);
        await host.CreateUserAsync("carol", cancellationToken);

        return host;
    }

    private static string Creates(
        int count
    ) => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":["""
        + string.Join(
            ',',
            Enumerable
                .Range(0, count)
                .Select(Create))
        + "]}";

    private static string Create(
        int index
    ) => $$$"""
        {"method":"POST","path":"/Users","bulkId":"b{{{index}}}","data":
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"user-{{{index}}}"}}
        """;

    private static string PaddedCreate(
        int bytes
    )
    {
        var request = Creates(1);
        return string.Concat(request.AsSpan(0, request.Length - 1), new string(' ', bytes - request.Length), "}");
    }

    private static string Id(
        JsonElement resource
    ) => Assert.IsType<string>(
        resource
            .GetProperty("id")
            .GetString(),
        exactMatch: false);

    private static string[] OperationStatuses(
        JsonElement result
    ) => result
        .GetProperty("Operations")
        .EnumerateArray()
        .Select(operation => Assert.IsType<string>(
            operation
                .GetProperty("status")
                .GetString(),
            exactMatch: false))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string[] UserNames(
        JsonElement list
    ) => list
        .GetProperty("Resources")
        .EnumerateArray()
        .Select(resource => Assert.IsType<string>(
            resource
                .GetProperty("userName")
                .GetString(),
            exactMatch: false))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static string[] SupportedFunctions(
        JsonElement configuration
    ) => s_functions
        .Where(function => configuration
            .GetProperty(function)
            .GetProperty("supported")
            .GetBoolean())

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static void AssertError(
        JsonElement error,
        string status
    )
    {
        Assert.Equal(
            [ScimProviderTestHost.ErrorSchema],
            error
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(schema => schema.GetString()));

        Assert.Equal(
            status,
            error
                .GetProperty("status")
                .GetString());

        Assert.False(error.TryGetProperty("scimType", out _));
    }
}
