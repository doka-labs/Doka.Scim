using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EncodedBossId = "Manager/A%2F";
    private static readonly string[] s_searchRequestSchemas = ["urn:ietf:params:scim:api:messages:2.0:SearchRequest"];

    private static readonly string s_bossUri =
        "https://test.example/scim/v2/Users/" + Uri.EscapeDataString(EncodedBossId);

    private static Dictionary<string, string> OrganizationFields() => new()
    {
        ["employeeNumber"] = "000412",
        ["costCenter"] = "CC-4",
        ["organization"] = "Example",
        ["division"] = "Engineering",
        ["department"] = "Research",
    };

    [Fact]
    public async Task GetEnterpriseSchema_OrganizationFields_PublishesOptionalStrings()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var descriptors = await ReadEnterpriseDescriptorsAsync(cancellationToken);

        // Assert
        Assert.All(
            OrganizationFields()
                .Keys,
            field =>
            {
                Assert.Equal(
                    "string",
                    descriptors[field]
                        .GetProperty("type")
                        .GetString());

                Assert.False(
                    descriptors[field]
                        .GetProperty("required")
                        .GetBoolean());
            });
    }

    [Fact]
    public async Task GetEnterpriseSchema_ManagerSubattributes_PublishesCaseExactUserReferenceAndReadOnlyDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var descriptors = await ReadEnterpriseDescriptorsAsync(cancellationToken);

        // Assert
        var manager = descriptors["manager"]
            .GetProperty("subAttributes")
            .EnumerateArray()
            .ToDictionary(item => Assert.IsType<string>(
                item
                    .GetProperty("name")
                    .GetString(),
                exactMatch: false));

        Assert.True(
            manager["value"]
                .GetProperty("caseExact")
                .GetBoolean());

        Assert.Equal(
            "User",
            Assert
                .Single(
                    manager["$ref"]
                        .GetProperty("referenceTypes")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "readOnly",
            manager["displayName"]
                .GetProperty("mutability")
                .GetString());
    }

    [Fact]
    public async Task PostUser_EnterpriseProfileWithClientDisplayName_StoresTheFieldsWithoutTheDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateEncodedBossAsync(cancellationToken);

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            EnterpriseProfileBody(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);
        using var loaded = await SendAsync(
            HttpMethod.Get,
            "Users/"
            + initial
                .RootElement
                .GetProperty("id")
                .GetString(),
            "cache",
            cancellationToken);

        using var stored = await ReadAsync(loaded, cancellationToken);
        AssertStoredEnterpriseProfile(stored.RootElement);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task WriteUser_ManagerValueInAnotherCase_Returns400InvalidValue(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var profile = await CreateEnterpriseProfileAsync(cancellationToken);
        var post = method == "POST";
        var invalid = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id, EnterpriseExtension },
            ["userName"] = post
                ? "another-employee"
                : "employee",
            [EnterpriseExtension] = new
            {
                manager = new Dictionary<string, string>
                {
                    ["value"] = EncodedBossId.ToLowerInvariant(),
                    ["$ref"] = s_bossUri,
                },
            },
        };

        // Act
        using var refused = await SendAsync(
            new HttpMethod(method),
            post
                ? "Users"
                : profile.Path,
            "cache",
            JsonSerializer.Serialize(invalid),
            cancellationToken);

        // Assert
        await AssertScimErrorAsync(refused, "invalidValue", cancellationToken);
    }

    [Fact]
    public async Task PatchUser_ManagerReferenceNotMatchingTheValue_Returns400InvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var profile = await CreateEnterpriseProfileAsync(cancellationToken);
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"replace","path":"{{EnterpriseExtension}}:manager.$ref","value":"{{profile.Path}}"}]}
            """;

        // Act
        using var mismatched = await SendAsync(HttpMethod.Patch, profile.Path, "cache", body, cancellationToken);

        // Assert
        await AssertScimErrorAsync(mismatched, "invalidValue", cancellationToken);
    }

    [Theory]
    [InlineData("employeeNumber", "412", "invalidValue")]
    [InlineData("manager.displayName", "\"Injected\"", "mutability")]
    public async Task PatchUser_InvalidEnterpriseFieldNextToAValidChange_RejectsTheWholeRequest(
        string field,
        string invalid,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var profile = await CreateEnterpriseProfileAsync(cancellationToken);
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"replace","path":"{{EnterpriseExtension}}:department","value":"Other"},
            {"op":"replace","path":"{{EnterpriseExtension}}:{{field}}","value":{{invalid}}}]}
            """;

        // Act
        using var refused = await SendAsync(HttpMethod.Patch, profile.Path, "cache", body, cancellationToken);

        // Assert
        await AssertScimErrorAsync(refused, expected, cancellationToken);
        using var loaded = await SendAsync(HttpMethod.Get, profile.Path, "cache", cancellationToken);
        using var stored = await ReadAsync(loaded, cancellationToken);
        Assert.Equal(
            profile.Version,
            stored
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        AssertStoredEnterpriseProfile(stored.RootElement);
    }

    [Fact]
    public async Task GetUser_SelectingEmployeeNumber_ReturnsOnlyThatEnterpriseField()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var profile = await CreateEnterpriseProfileAsync(cancellationToken);

        // Act
        using var selection = await SendAsync(
            HttpMethod.Get,
            profile.Path + "?attributes=" + Uri.EscapeDataString(EnterpriseExtension + ":employeeNumber"),
            "cache",
            cancellationToken);

        // Assert
        using var selected = await ReadAsync(selection, cancellationToken);
        Assert.True(
            JsonElement.DeepEquals(
                JsonSerializer.SerializeToElement(new { employeeNumber = "000412" }),
                selected.RootElement.GetProperty(EnterpriseExtension)));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task PostSearch_ManagerValue_MatchesCaseExactly(
        bool upperCase,
        int count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateEnterpriseProfileAsync(cancellationToken);
        var candidate = upperCase
            ? EncodedBossId.ToUpperInvariant()
            : EncodedBossId;

        var body = JsonSerializer.Serialize(
            new
            {
                schemas = s_searchRequestSchemas,
                filter = EnterpriseExtension + ":manager.value eq " + JsonSerializer.Serialize(candidate),
                startIndex = 1,
            });

        // Act
        using var page = await SendAsync(HttpMethod.Post, "Users/.search", "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        using var found = await ReadAsync(page, cancellationToken);
        Assert.Equal(
            count,
            found
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task PatchUser_ManagerValueAndReferenceTogether_ReassignsTheManager()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var profile = await CreateEnterpriseProfileAsync(cancellationToken);
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"replace","path":"{{EnterpriseExtension}}:manager.$ref","value":"{{profile.Path}}"},
            {"op":"replace","path":"{{EnterpriseExtension}}:manager.value","value":"{{profile.Id}}"}]}
            """;

        // Act
        using var reassigned = await SendAsync(HttpMethod.Patch, profile.Path, "cache", body, cancellationToken);

        // Assert
        Assert.True(reassigned.IsSuccessStatusCode);
        using var refreshed = await SendAsync(HttpMethod.Get, profile.Path, "cache", cancellationToken);
        using var final = await ReadAsync(refreshed, cancellationToken);
        var currentManager = ReadManager(final.RootElement);
        Assert.Equal(
            profile.Id,
            currentManager
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            profile.Path,
            currentManager
                .GetProperty("$ref")
                .GetString());
    }

    private async Task<Dictionary<string, JsonElement>> ReadEnterpriseDescriptorsAsync(
        CancellationToken cancellationToken
    )
    {
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/features/Schemas/" + EnterpriseExtension,
            "source-a",
            cancellationToken);

        discovery.EnsureSuccessStatusCode();
        using var metadata = await ReadAsync(discovery, cancellationToken);

        return metadata
            .RootElement
            .GetProperty("attributes")
            .EnumerateArray()
            .ToDictionary(
                item => Assert.IsType<string>(
                    item
                        .GetProperty("name")
                        .GetString(),
                    exactMatch: false),
                item => item.Clone());
    }

    private async Task CreateEncodedBossAsync(
        CancellationToken cancellationToken
    )
    {
        await using var di = App.Services.CreateAsyncScope();
        var store = di.ServiceProvider.GetRequiredService<EfScimStore<HostContext>>();
        var user = ScimIdentityResourceTypes.User;
        var supervisor = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"supervisor"}"""u8.ToArray(),
            user);

        await store.CreateCycleAsync(
            [new ScimBulkCreate(EncodedBossId, new ScimProvisioningScope("a", "a", "cache"), user, supervisor)],
            cancellationToken);
    }

    private static string EnterpriseProfileBody()
    {
        var profile = Assert
            .IsType<JsonNode>(JsonSerializer.SerializeToNode(OrganizationFields()), exactMatch: false)
            .AsObject();

        profile["manager"] = new JsonObject
        {
            ["value"] = EncodedBossId,
            ["$ref"] = s_bossUri,
            ["displayName"] = "client-supplied",
        };

        return JsonSerializer.Serialize(
            new Dictionary<string, object>
            {
                ["schemas"] = new[] { ScimIdentitySchemas.User.Id, EnterpriseExtension },
                ["userName"] = "employee",
                [EnterpriseExtension] = profile,
            });
    }

    private async Task<(string Id, string Path, string? Version)> CreateEnterpriseProfileAsync(
        CancellationToken cancellationToken
    )
    {
        await CreateEncodedBossAsync(cancellationToken);
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            EnterpriseProfileBody(),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);
        var id = Assert.IsType<string>(
            initial
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        return (id, "Users/" + id, initial
            .RootElement
            .GetProperty("meta")
            .GetProperty("version")
            .GetString());
    }

    private static void AssertStoredEnterpriseProfile(
        JsonElement user
    )
    {
        var data = user.GetProperty(EnterpriseExtension);
        foreach (var (field, value) in OrganizationFields())
        {
            Assert.Equal(
                value,
                data
                    .GetProperty(field)
                    .GetString());
        }

        var reference = data.GetProperty("manager");
        Assert.Equal(
            EncodedBossId,
            reference
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            s_bossUri,
            reference
                .GetProperty("$ref")
                .GetString());

        Assert.False(reference.TryGetProperty("displayName", out var label) && label.ValueEquals("client-supplied"));
    }

    private static async Task AssertScimErrorAsync(
        HttpResponseMessage response,
        string scimType,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            scimType,
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }
}
