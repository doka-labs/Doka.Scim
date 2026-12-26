namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string NameActor = "cache";

    [Fact]
    public async Task GetUserSchema_UserNameAndDisplayName_PublishesRequirednessAndCharacteristics()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var attributes = await ReadUserSchemaAttributesAsync(cancellationToken);

        // Assert
        Assert.True(
            attributes["userName"]
                .GetProperty("required")
                .GetBoolean());

        var display = attributes["displayName"];
        Assert.False(
            display
                .GetProperty("required")
                .GetBoolean());

        Assert.Equal(
            "readWrite",
            display
                .GetProperty("mutability")
                .GetString());

        Assert.Equal(
            "default",
            display
                .GetProperty("returned")
                .GetString());
    }

    [Fact]
    public async Task PostUsers_WithoutUserName_ReturnsBadRequestWithInvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string body = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"]}""";

        // Act
        using var rejected = await SendAsync(HttpMethod.Post, "Users", NameActor, body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var error = await ReadAsync(rejected, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task PostUsers_WithOnlyUserName_ReturnsTheCoreSchemaWithoutDisplayName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string body = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"minimal"}""";

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Users", NameActor, body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);
        Assert.Equal(
            ScimIdentitySchemas.User.Id,
            Assert
                .Single(
                    initial
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.False(initial.RootElement.TryGetProperty("displayName", out _));
    }

    [Fact]
    public async Task PatchDisplayName_ValueWithEscapedQuotes_StoresTheValueVerbatim()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateMinimalUserAsync(cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"add","path":"displayName",
            "value":"A \"quoted\" name"}]}
            """;

        // Act
        using var patch = await SendAsync(HttpMethod.Patch, path, NameActor, body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        using var fetched = await SendAsync(HttpMethod.Get, path, NameActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var stored = await ReadAsync(fetched, cancellationToken);
        Assert.Equal(
            "minimal",
            stored
                .RootElement
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            "A \"quoted\" name",
            stored
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task GetUserSchema_Name_PublishesASingleComplexAttribute()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var name = (await ReadUserSchemaAttributesAsync(cancellationToken))["name"];

        // Assert
        Assert.Equal(
            "complex",
            name
                .GetProperty("type")
                .GetString());

        Assert.False(
            name
                .GetProperty("multiValued")
                .GetBoolean());
    }

    [Fact]
    public async Task GetUserSchema_NameComponents_PublishesSixOptionalReadWriteStrings()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var descriptors = (await ReadUserSchemaAttributesAsync(cancellationToken))["name"]
            .GetProperty("subAttributes")
            .EnumerateArray()
            .ToArray();

        // Assert
        Assert.Equal(
            AllNameComponents()
                .Keys
                .Order(StringComparer.Ordinal),
            descriptors
                .Select(field => Assert.IsType<string>(
                    field
                        .GetProperty("name")
                        .GetString(),
                    exactMatch: false))
                .Order(StringComparer.Ordinal));

        foreach (var field in descriptors)
        {
            Assert.Equal(
                "string",
                field
                    .GetProperty("type")
                    .GetString());

            Assert.False(
                field
                    .GetProperty("required")
                    .GetBoolean());

            Assert.Equal(
                "readWrite",
                field
                    .GetProperty("mutability")
                    .GetString());
        }
    }

    [Fact]
    public async Task PostUsers_AllNameComponents_StoresEveryComponentUnchanged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var components = AllNameComponents();

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            NameInput(components),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);
        var item = "Users/"
            + initial
                .RootElement
                .GetProperty("id")
                .GetString();

        using var stored = await SendAsync(HttpMethod.Get, item, "source-a", cancellationToken);
        using var full = await ReadAsync(stored, cancellationToken);
        Assert.True(
            JsonElement.DeepEquals(
                JsonSerializer.SerializeToElement(components),
                full.RootElement.GetProperty("name")));
    }

    [Fact]
    public async Task GetUser_AttributesSelectingOneNameComponent_ReturnsOnlyThatComponent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var item = await CreateNamedUserAsync(AllNameComponents(), cancellationToken);

        // Act
        using var projected = await SendAsync(
            HttpMethod.Get,
            item + "?attributes=name.honorificSuffix",
            "source-a",
            cancellationToken);

        // Assert
        using var selection = await ReadAsync(projected, cancellationToken);
        Assert.True(
            JsonElement.DeepEquals(
                JsonSerializer.SerializeToElement(new { honorificSuffix = "Jr" }),
                selection.RootElement.GetProperty("name")));
    }

    [Theory]
    [InlineData("formatted", "A. Winter")]
    [InlineData("familyName", "Winter")]
    public async Task PutUser_SingleNameComponent_ReplacesTheWholeName(
        string component,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var item = await CreateNamedUserAsync(AllNameComponents(), cancellationToken);
        var supplied = new Dictionary<string, string>(StringComparer.Ordinal) { [component] = value };

        // Act
        using var replaced = await SendAsync(HttpMethod.Put, item, "source-a", NameInput(supplied), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        using var reloaded = await SendAsync(HttpMethod.Get, item, "source-a", cancellationToken);
        using var result = await ReadAsync(reloaded, cancellationToken);
        Assert.True(
            JsonElement.DeepEquals(
                JsonSerializer.SerializeToElement(supplied),
                result.RootElement.GetProperty("name")));
    }

    [Theory]
    [InlineData("formatted", "A. Winter")]
    [InlineData("familyName", "Summer")]
    public async Task PatchUser_OneNameComponent_ChangesOnlyThatComponent(
        string component,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var item = await CreateNamedUserAsync(AllNameComponents(), cancellationToken);
        var expected = AllNameComponents();
        expected[component] = value;

        // Act
        using var patched = await SendAsync(
            HttpMethod.Patch,
            item,
            "source-a",
            JsonSerializer.Serialize(
                new
                {
                    schemas = s_patchSchemas,
                    Operations = new[]
                    {
                        new
                        {
                            op = "replace",
                            path = "name." + component,
                            value,
                        },
                    },
                }),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        using var reloaded = await SendAsync(HttpMethod.Get, item, "source-a", cancellationToken);
        using var result = await ReadAsync(reloaded, cancellationToken);
        Assert.True(
            JsonElement.DeepEquals(
                JsonSerializer.SerializeToElement(expected),
                result.RootElement.GetProperty("name")));
    }

    private static Dictionary<string, string> AllNameComponents() => new(StringComparer.Ordinal)
    {
        ["formatted"] = "Dr Anna Maria Winter Jr",
        ["honorificPrefix"] = "Dr",
        ["givenName"] = "Anna",
        ["middleName"] = "Maria",
        ["familyName"] = "Winter",
        ["honorificSuffix"] = "Jr",
    };

    private static string NameInput(
        Dictionary<string, string> supplied
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.User.Id },
            userName = "name-fixture",
            name = supplied,
        });

    private async Task<Dictionary<string, JsonElement>> ReadUserSchemaAttributesAsync(
        CancellationToken cancellationToken
    )
    {
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/features/Schemas/" + ScimIdentitySchemas.User.Id,
            "source-a",
            cancellationToken);

        discovery.EnsureSuccessStatusCode();
        using var schema = await ReadAsync(discovery, cancellationToken);

        return schema
            .RootElement
            .GetProperty("attributes")
            .EnumerateArray()
            .ToDictionary(
                field => Assert.IsType<string>(
                    field
                        .GetProperty("name")
                        .GetString(),
                    exactMatch: false),
                field => field.Clone());
    }

    private async Task<string> CreateMinimalUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            NameActor,
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"minimal"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);

        return "Users/"
            + initial
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private async Task<string> CreateNamedUserAsync(
        Dictionary<string, string> components,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            NameInput(components),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);

        return "Users/"
            + initial
                .RootElement
                .GetProperty("id")
                .GetString();
    }
}
