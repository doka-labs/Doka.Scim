using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Channels;

public sealed class ScimChannelFieldTests
{
    private static readonly ScimResourceTypeDefinition s_staff = new("Staff", "/Staff", ScimIdentitySchemas.User);

    [Fact]
    public async Task Bulk_DifferentValueOfAReadOnlyField_Returns403ForThatOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, ScimChannelHttp.WithoutTitleWriteAndNickName);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);

        // Act
        var envelope = await Patch(host, id, "title", "Chief", cancellationToken);
        policy.ChannelOf = null;
        var stored = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal("403", Status(envelope));
        Assert.Equal(
            "Boss",
            stored
                .GetProperty("title")
                .GetString());
    }

    [Fact]
    public async Task Bulk_EqualValueOfAReadOnlyField_AcceptsThatOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, ScimChannelHttp.WithoutTitleWriteAndNickName);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);

        // Act
        var envelope = await Patch(host, id, "title", "Boss", cancellationToken);

        // Assert
        Assert.Equal("200", Status(envelope));
    }

    [Fact]
    public async Task Search_FilterOnAHiddenField_FindsNothingWithout403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, ScimChannelHttp.WithoutTitleWriteAndNickName);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);

        // Act
        var (status, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=nickName%20eq%20%22Al%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            0,
            page
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Search_FilterOnAReadableField_FindsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, ScimChannelHttp.WithoutTitleWriteAndNickName);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await ScimChannelHttp.CreateAliceAsync(host, policy, cancellationToken);

        // Act
        var (status, page) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=title%20eq%20%22Boss%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            1,
            page
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Schemas_ChannelHidingAField_DescribesOnlyTheReadableAttributes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, ScimChannelHttp.WithoutTitleWriteAndNickName);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        policy.ChannelOf = _ => ScimChannelHttp.Restricted;

        // Act
        var schema = await host.ReadAsync(
            HttpMethod.Get,
            "/Schemas/" + ScimIdentitySchemas.User.Id,
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        var names = schema
            .GetProperty("attributes")
            .EnumerateArray()
            .Select(attribute => attribute
                .GetProperty("name")
                .GetString())
            .ToList();

        Assert.Contains("title", names);
        Assert.DoesNotContain("nickName", names);
    }

    [Fact]
    public async Task ResourceTypes_UngrantedTypeSharingAGrantedSchema_ListsOnlyTheGrantedType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = UserOnlyPolicy(s_staff);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var list = await host.ReadAsync(HttpMethod.Get, "/ResourceTypes", HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(["User"], Names(list, "name"));
    }

    [Fact]
    public async Task ResourceTypes_FullChannelOfTheSameHost_ListsEveryMountedType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = UserOnlyPolicy(s_staff);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        policy.ChannelOf = null;

        // Act
        var list = await host.ReadAsync(HttpMethod.Get, "/ResourceTypes", HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            ["Staff", "User"],
            Names(list, "name")
                .Order(StringComparer.Ordinal)
                .ToList());
    }

    [Fact]
    public async Task Schemas_ChannelWithoutTheGroupType_ListsOnlyTheSchemaOfItsType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = UserOnlyPolicy(ScimIdentityResourceTypes.Group);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var list = await host.ReadAsync(HttpMethod.Get, "/Schemas", HttpStatusCode.OK, cancellationToken);

        // Assert
        var ids = Names(list, "id");
        Assert.Contains(ScimIdentitySchemas.User.Id, ids);
        Assert.DoesNotContain(ScimIdentitySchemas.Group.Id, ids);
    }

    [Fact]
    public async Task Schemas_FullChannelOfTheSameHost_ListsTheGroupSchema()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = UserOnlyPolicy(ScimIdentityResourceTypes.Group);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        policy.ChannelOf = null;

        // Act
        var list = await host.ReadAsync(HttpMethod.Get, "/Schemas", HttpStatusCode.OK, cancellationToken);

        // Assert
        var ids = Names(list, "id");
        Assert.Contains(ScimIdentitySchemas.User.Id, ids);
        Assert.Contains(ScimIdentitySchemas.Group.Id, ids);
    }

    [Theory]
    [InlineData(ScimChannelOperations.Bulk)]
    [InlineData(ScimChannelOperations.Patch)]
    public async Task ServiceProviderConfig_ChannelWithoutTheOperation_ReportsItUnsupported(
        ScimChannelOperations missing
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All & ~missing);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        policy.ChannelOf = _ => ScimChannelHttp.Restricted;

        // Act
        var configuration = await host.ReadAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.False(Supported(configuration, Capability(missing)));
    }

    [Theory]
    [InlineData(ScimChannelOperations.Bulk)]
    [InlineData(ScimChannelOperations.Patch)]
    public async Task ServiceProviderConfig_ChannelWithTheOperation_ReportsItSupported(
        ScimChannelOperations listed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        policy.ChannelOf = _ => ScimChannelHttp.Restricted;

        // Act
        var configuration = await host.ReadAsync(
            HttpMethod.Get,
            "/ServiceProviderConfig",
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.True(Supported(configuration, Capability(listed)));
    }

    /// <summary>
    ///     Mounts the user type and the other type, and runs every caller as a channel granted only users.
    /// </summary>
    private static ScimProviderTestPolicy UserOnlyPolicy(
        ScimResourceTypeDefinition other
    ) => new()
    {
        MountedTypes = [ScimIdentityResourceTypes.User, other],
        ExtraChannels = _ =>
        [
            new ScimChannel(
                ScimChannelHttp.Restricted,
                ScimChannelKind.Scim,
                ScimTestChannels.All,
                [],
                [ScimTestChannels.Full(ScimIdentityResourceTypes.User)])
            {
                TenantId = ScimProviderTestPolicy.TenantId,
            },
        ],
        ChannelOf = _ => ScimChannelHttp.Restricted,
    };

    private static List<string?> Names(
        JsonElement list,
        string member
    ) => list
        .GetProperty("Resources")
        .EnumerateArray()
        .Select(item => item
            .GetProperty(member)
            .GetString())

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToList();

    private static Task<JsonElement> Patch(
        ScimProviderTestHost host,
        string id,
        string path,
        string value,
        CancellationToken cancellationToken
    ) => host.ReadAsync(
        HttpMethod.Post,
        "/Bulk",
        HttpStatusCode.OK,
        cancellationToken,
        ScimChannelHttp.Bulk(
            $$"""
            {"method":"PATCH","path":"/Users/{{id}}","data":{{ScimChannelHttp.Patch(path, value)}}}
            """));

    private static string? Status(
        JsonElement envelope
    ) => envelope
        .GetProperty("Operations")[0]
        .GetProperty("status")
        .GetString();

    private static string Capability(
        ScimChannelOperations operation
    ) => operation == ScimChannelOperations.Bulk
        ? "bulk"
        : "patch";

    private static bool Supported(
        JsonElement configuration,
        string capability
    ) => configuration
        .GetProperty(capability)
        .GetProperty("supported")
        .GetBoolean();
}
