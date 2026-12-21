using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimCapabilityOptOutTests
{
    private const string RenameAlice = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"displayName","value":"Renamed"}]}
        """;

    private const string AssignPassword = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"replace","path":"password","value":"Fd7#correct-horse-battery-staple-42"}]}
        """;

    private const string FilterBob = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"filter":"userName eq \"bob\""}
        """;

    private const string CreateAlice = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"first",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}}]}
        """;

    private const string CreateAliceWithPassword = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","path":"/Users","bulkId":"first",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice",
        "password":"Fd7#correct-horse-battery-staple-42"}}]}
        """;

    private static readonly string[] s_functions = ["patch", "bulk", "filter", "sort", "changePassword", "etag"];

    [Fact]
    public async Task PatchUser_PatchSwitchedOff_Returns501()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new ScimServiceCapabilities([Bearer()], false), cancellationToken);
        var id = Id(await host.CreateUserAsync("alice", cancellationToken));

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            RenameAlice);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, errorStatus);
        AssertNotImplemented(error);
    }

    [Fact]
    public async Task PostBulk_PatchOperationAndPatchSwitchedOff_ReportsStatus501ForTheOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(new ScimServiceCapabilities([Bearer()], false), cancellationToken);
        var id = Id(await host.CreateUserAsync("alice", cancellationToken));
        var request = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
            {"method":"PATCH","path":"/Users/{{id}}","data":{{RenameAlice}}}]}
            """;

        // Act
        var (resultStatus, result) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, resultStatus);
        AssertNotImplemented(AssertOperationError(result));
    }

    [Fact]
    public async Task GetUsers_FilterSwitchedOff_Returns501()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities([Bearer()], filter: false);
        await using var host = await StartAsync(capabilities, cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22bob%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, errorStatus);
        AssertNotImplemented(error);
    }

    [Fact]
    public async Task PostCollectionSearch_FilterSwitchedOff_Returns501()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities([Bearer()], filter: false);
        await using var host = await StartAsync(capabilities, cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search",
            cancellationToken,
            FilterBob);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, errorStatus);
        AssertNotImplemented(error);
    }

    [Fact]
    public async Task GetUsers_SortSwitchedOff_Returns501()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities([Bearer()], sort: false);
        await using var host = await StartAsync(capabilities, cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Get, "/Users?sortBy=userName", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, errorStatus);
        AssertNotImplemented(error);
    }

    [Fact]
    public async Task GetUsers_FilterAndOnlySortSwitchedOff_ReturnsTheMatchingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities([Bearer()], sort: false);
        await using var host = await StartAsync(capabilities, cancellationToken);
        await host.CreateUserAsync("bob", cancellationToken);

        // Act
        var (listStatus, list) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22bob%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Equal(
            1,
            list
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(null, 0)]
    [InlineData(0, 0)]
    public async Task PostBulk_ZeroBulkLimit_Returns501WithoutWriting(
        int? operations,
        int? bytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities(
            [Bearer()],
            bulkMaxOperations: operations,
            bulkMaxPayloadSize: bytes);

        await using var host = await StartAsync(capabilities, cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, CreateAlice);

        var (usersStatus, users) = await host.AnswerAsync(HttpMethod.Get, "/Users", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, errorStatus);
        Assert.Equal(HttpStatusCode.OK, usersStatus);
        AssertNotImplemented(error);
        Assert.Equal(
            0,
            users
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task PostBulk_ZeroBulkLimitAndHostBulkOptions_Returns501()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = new ScimServiceCapabilities([Bearer()], bulkMaxOperations: 0),
            BulkOptions = new ScimBulkOptions(),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(HttpMethod.Post, "/Bulk", cancellationToken, CreateAlice);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, errorStatus);
        AssertNotImplemented(error);
    }

    [Fact]
    public async Task PostUser_PasswordAndPasswordAssignmentSwitchedOff_Returns501()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities([Bearer()], changePassword: false);
        await using var host = await StartAsync(capabilities, cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice",
            "password":"Fd7#correct-horse-battery-staple-42"}
            """);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, errorStatus);
        AssertNotImplemented(error);
    }

    [Fact]
    public async Task PatchUser_PasswordAndPasswordAssignmentSwitchedOff_Returns501()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities([Bearer()], changePassword: false);
        await using var host = await StartAsync(capabilities, cancellationToken);
        var id = Id(await host.CreateUserAsync("alice", cancellationToken));

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            AssignPassword);

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, errorStatus);
        AssertNotImplemented(error);
    }

    [Fact]
    public async Task PostBulk_UserPasswordAndPasswordAssignmentSwitchedOff_ReportsStatus501ForTheOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities([Bearer()], changePassword: false);
        await using var host = await StartAsync(capabilities, cancellationToken);

        // Act
        var (resultStatus, result) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Bulk",
            cancellationToken,
            CreateAliceWithPassword);

        // Assert
        Assert.Equal(HttpStatusCode.OK, resultStatus);
        AssertNotImplemented(AssertOperationError(result));
    }

    [Fact]
    public async Task PatchUser_OnlyPasswordAssignmentSwitchedOff_ReplacesTheAttribute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities([Bearer()], changePassword: false);
        await using var host = await StartAsync(capabilities, cancellationToken);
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

    [Theory]
    [InlineData("patch")]
    [InlineData("bulk")]
    [InlineData("filter")]
    [InlineData("sort")]
    [InlineData("changePassword")]
    public async Task GetServiceProviderConfig_OneFunctionSwitchedOff_PublishesOnlyThatFunctionAsUnsupported(
        string function
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities(
            [Bearer()],
            function != "patch",
            function != "filter",
            function != "sort",
            function != "changePassword",
            bulkMaxOperations: function == "bulk"
                ? 0
                : null);

        await using var host = await StartAsync(capabilities, cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        Assert.Equal(s_functions.Except([function]), SupportedFunctions(configuration));
    }

    [Fact]
    public async Task GetServiceProviderConfig_BulkSwitchedOff_PublishesZeroBulkLimits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = new ScimServiceCapabilities([Bearer()], bulkMaxOperations: 0),
            BulkOptions = new ScimBulkOptions(),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var (configurationStatus, configuration) = await host.AnswerAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, configurationStatus);
        var bulk = configuration.GetProperty("bulk");
        Assert.False(
            bulk
                .GetProperty("supported")
                .GetBoolean());

        Assert.Equal(
            0,
            bulk
                .GetProperty("maxOperations")
                .GetInt32());

        Assert.Equal(
            0,
            bulk
                .GetProperty("maxPayloadSize")
                .GetInt32());
    }

    [Fact]
    public async Task
        GetServiceProviderConfig_EtagDeclaredUnsupportedOnTheMappedProvider_PublishesTheServedEtagSupport()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var capabilities = new ScimServiceCapabilities([Bearer()], etag: false);
        await using var host = await StartAsync(capabilities, cancellationToken);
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

    private static ScimAuthenticationScheme Bearer() => new("oauthbearertoken", "Bearer", "Test bearer token.");

    private static Task<ScimProviderTestHost> StartAsync(
        ScimServiceCapabilities capabilities,
        CancellationToken cancellationToken
    ) => ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy { Capabilities = capabilities }, cancellationToken);

    private static string Id(
        JsonElement resource
    ) => Assert.IsType<string>(
        resource
            .GetProperty("id")
            .GetString(),
        exactMatch: false);

    private static JsonElement AssertOperationError(
        JsonElement result
    )
    {
        var operation = Assert.Single(
            result
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "501",
            operation
                .GetProperty("status")
                .GetString());

        return operation.GetProperty("response");
    }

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

    private static void AssertNotImplemented(
        JsonElement error
    )
    {
        Assert.Equal(
            [ScimProviderTestHost.ErrorSchema],
            error
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(schema => schema.GetString()));

        Assert.Equal(
            "501",
            error
                .GetProperty("status")
                .GetString());

        Assert.False(error.TryGetProperty("scimType", out _));
    }
}
