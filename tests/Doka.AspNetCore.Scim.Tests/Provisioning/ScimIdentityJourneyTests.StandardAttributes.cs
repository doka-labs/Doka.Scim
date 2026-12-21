namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string StandardEnterprise = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";
    private const string SchemaFailure = "The resource does not satisfy its schema.";

    private const string StandardReference = "https://photos.example/Profiles/Anna.jpg";

    private static readonly string[] s_standardLists =
        ["emails", "phoneNumbers", "ims", "photos", "addresses", "entitlements", "roles", "x509Certificates"];

    private static readonly (string Path, string Value)[] s_standardTextAttributes =
    [
        ("name.formatted", "Ms Anna Example"),
        ("name.familyName", "Example"),
        ("name.givenName", "Anna"),
        ("name.middleName", "Maria"),
        ("name.honorificPrefix", "Ms"),
        ("name.honorificSuffix", "Jr"),
        ("displayName", "Anna Example"),
        ("nickName", "Annie"),
        ("title", "Vice President"),
        ("userType", "Employee"),
        ("preferredLanguage", "en-US"),
        ("locale", "en-US"),
        ("timezone", "America/Los_Angeles"),
        ("emails.value", "Anna@example.com"),
        ("emails.display", "Office Mail"),
        ("emails.type", "work"),
        ("phoneNumbers.value", "tel:+1-201-555-0123;ext=Front"),
        ("phoneNumbers.display", "Desk Phone"),
        ("phoneNumbers.type", "mobile"),
        ("ims.value", "anna@chat.example"),
        ("ims.display", "Chat Handle"),
        ("ims.type", "xmpp"),
        ("photos.display", "Portrait"),
        ("photos.type", "thumbnail"),
        ("addresses.formatted", "100 Universal City Plaza"),
        ("addresses.streetAddress", "100 Universal City Plaza"),
        ("addresses.locality", "Hollywood"),
        ("addresses.region", "CA"),
        ("addresses.postalCode", "91608 Ab"),
        ("addresses.country", "US"),
        ("addresses.type", "home"),
        ("entitlements.value", "Read Access"),
        ("entitlements.display", "Reader"),
        ("entitlements.type", "Licensed"),
        ("roles.value", "Team Lead"),
        ("roles.display", "Lead"),
        ("roles.type", "Assigned"),
        ("x509Certificates.display", "Signing Key"),
        ("x509Certificates.type", "Signing"),
        (StandardEnterprise + ":employeeNumber", "E-412a"),
        (StandardEnterprise + ":costCenter", "Cost Center A"),
        (StandardEnterprise + ":organization", "Example Corp"),
        (StandardEnterprise + ":division", "Engineering"),
        (StandardEnterprise + ":department", "Research"),
    ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> StandardTextPaths => new(s_standardTextAttributes.Select(row => row.Path));

    public static TheoryData<string, string> StandardTextAttributes

        // WHY: The theory rows keep their explicit projection instead of a spread.
        // ReSharper disable once UseCollectionExpression
        => new(s_standardTextAttributes.Select(row => (row.Path, row.Value)));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string, bool> StandardTextAttributesInEitherCase => new(
        s_standardTextAttributes.SelectMany(row
            => new[] { (row.Path, row.Value, true), (row.Path, row.Value, false) }));

    [Theory]
    [MemberData(nameof(StandardTextPaths))]
    public async Task PostUser_NumberForAStandardTextAttribute_Returns400InvalidValue(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Users",
            "binary",
            StandardUser(path, JsonValue.Create(42)),
            cancellationToken);

        // Assert
        await AssertStandardRefusalAsync(refused, "invalidValue", SchemaFailure, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(StandardTextAttributes))]
    public async Task PostUser_StandardTextAttribute_ReturnsItByDefault(
        string path,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "binary",
            StandardUser(path, JsonValue.Create(value)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);
        Assert.Equal(value, StandardValue(receipt.RootElement, path));
    }

    [Theory]
    [MemberData(nameof(StandardTextAttributes))]
    public async Task GetUser_StandardTextAttribute_ReturnsItByDefault(
        string path,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateStandardUserAsync(path, JsonValue.Create(value), cancellationToken);

        // Act
        using var fetched = await SendAsync(HttpMethod.Get, "Users/" + id, "binary", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        using var stored = await ReadAsync(fetched, cancellationToken);
        Assert.Equal(value, StandardValue(stored.RootElement, path));
    }

    [Theory]
    [MemberData(nameof(StandardTextAttributesInEitherCase))]
    public async Task SearchUsers_StandardTextAttributeInAnotherCase_MatchesTheUser(
        string path,
        string value,
        bool upperCase
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateStandardUserAsync(path, JsonValue.Create(value), cancellationToken);
        var literal = upperCase
            ? value.ToUpperInvariant()
            : value.ToLowerInvariant();

        // Act
        var matches = await StandardMatchesAsync(path, literal, "Users", cancellationToken);

        // Assert
        Assert.Equal([id], matches);
    }

    [Theory]
    [InlineData("profileUrl")]
    [InlineData("photos.value")]
    public async Task PostUser_StandardReference_ReturnsItByDefault(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "binary",
            StandardUser(path, JsonValue.Create(StandardReference)),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);
        Assert.Equal(StandardReference, StandardValue(receipt.RootElement, path));
    }

    [Theory]
    [InlineData("profileUrl", StandardReference, 1)]
    [InlineData("profileUrl", "https://photos.example/profiles/anna.jpg", 0)]
    [InlineData("photos.value", StandardReference, 1)]
    [InlineData("photos.value", "https://photos.example/profiles/anna.jpg", 0)]
    public async Task SearchUsers_StandardReference_MatchesOnlyInItsOwnCase(
        string path,
        string literal,
        int matches
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateStandardUserAsync(path, JsonValue.Create(StandardReference), cancellationToken);

        // Act
        var found = await StandardMatchesAsync(path, literal, "Users", cancellationToken);

        // Assert
        Assert.Equal(
            Enumerable
                .Repeat(id, matches)
                .ToArray(),
            found);
    }

    [Theory]
    [InlineData("displayName", "42")]
    [InlineData("name.givenName", "true")]
    [InlineData("nickName", "[\"Annie\"]")]
    [InlineData("profileUrl", "17")]
    [InlineData("title", "{\"value\":\"Lead\"}")]
    [InlineData("userType", "1.5")]
    [InlineData("active", "\"true\"")]
    [InlineData("emails.value", "7")]
    [InlineData("emails.primary", "\"yes\"")]
    [InlineData("phoneNumbers.primary", "1")]
    [InlineData("ims.primary", "\"true\"")]
    [InlineData("photos.value", "false")]
    [InlineData("photos.primary", "0")]
    [InlineData("addresses.locality", "12")]
    [InlineData("entitlements.primary", "\"no\"")]
    [InlineData("roles.value", "3")]
    [InlineData("roles.primary", "\"false\"")]
    [InlineData("x509Certificates.primary", "\"true\"")]
    [InlineData("x509Certificates.value", "5")]
    [InlineData(StandardEnterprise + ":costCenter", "4")]
    [InlineData("addresses.country", "\"DEU\"")]
    [InlineData("addresses.country", "\"U\"")]
    [InlineData("locale", "\"en US\"")]
    [InlineData("timezone", "\"Europe/Not A Zone\"")]
    [InlineData("preferredLanguage", "\"en;q=2\"")]
    public async Task PostUser_InvalidStandardAttributeValue_Returns400WithoutWriting(
        string path,
        string json
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Users",
            "binary",
            StandardUser(path, JsonNode.Parse(json)),
            cancellationToken);

        // Assert
        await AssertStandardRefusalAsync(refused, "invalidValue", SchemaFailure, cancellationToken);
        using var listed = await SendAsync(HttpMethod.Get, "Users?startIndex=1", "binary", cancellationToken);
        using var page = await ReadAsync(listed, cancellationToken);
        Assert.Equal(
            0,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task PostUser_SubmittedGroups_IgnoresTheReadOnlyView()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string body = """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"member",
             "groups":[{"value":"client-group"}]}
            """;

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Users", "binary", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var user = await ReadAsync(created, cancellationToken);
        Assert.False(user.RootElement.TryGetProperty("groups", out _));
    }

    [Fact]
    public async Task PostGroup_WithoutDisplayName_Returns400InvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string body = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"]}""";

        // Act
        using var refused = await SendAsync(HttpMethod.Post, "Groups", "binary", body, cancellationToken);

        // Assert
        await AssertStandardRefusalAsync(refused, "invalidValue", SchemaFailure, cancellationToken);
    }

    [Fact]
    public async Task PostGroup_UserMember_ReturnsTheMemberWithTypeAndReference()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var userId = await CreateStandardMemberAsync(cancellationToken);

        // Act
        using var grouped = await SendAsync(
            HttpMethod.Post,
            "Groups",
            "binary",
            StaffGroupBody(userId),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, grouped.StatusCode);
        using var group = await ReadAsync(grouped, cancellationToken);
        var member = Assert.Single(
            group
                .RootElement
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(userId, StandardValue(member, "value"));
        Assert.Equal("User", StandardValue(member, "type"));
        Assert.EndsWith("Users/" + userId, StandardValue(member, "$ref"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchGroups_DisplayNameInAnotherCase_MatchesTheGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, groupId) = await CreateStaffGroupAsync(cancellationToken);

        // Act
        var matches = await StandardMatchesAsync("displayName", "STAFF", "Groups", cancellationToken);

        // Assert
        Assert.Equal([groupId], matches);
    }

    [Fact]
    public async Task GetUser_MemberOfAGroup_ReturnsTheDirectGroupView()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (userId, groupId) = await CreateStaffGroupAsync(cancellationToken);

        // Act
        using var fetched = await SendAsync(HttpMethod.Get, "Users/" + userId, "binary", cancellationToken);

        // Assert
        using var view = await ReadAsync(fetched, cancellationToken);
        var membership = Assert.Single(
            view
                .RootElement
                .GetProperty("groups")
                .EnumerateArray());

        Assert.Equal(groupId, StandardValue(membership, "value"));
        Assert.Equal("Staff", StandardValue(membership, "display"));
        Assert.Equal("direct", StandardValue(membership, "type"));
        Assert.EndsWith("Groups/" + groupId, StandardValue(membership, "$ref"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PatchUser_AddingGroups_Returns400Mutability()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (userId, _) = await CreateStaffGroupAsync(cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"add","path":"groups","value":[{"value":"client-group"}]}]}
            """;

        // Act
        using var refused = await SendAsync(HttpMethod.Patch, "Users/" + userId, "binary", body, cancellationToken);

        // Assert
        await AssertStandardRefusalAsync(
            refused,
            "mutability",
            "The operation cannot modify the selected attribute.",
            cancellationToken);
    }

    [Fact]
    public async Task PatchGroup_ChangingAMemberType_Returns400Mutability()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (userId, groupId) = await CreateStaffGroupAsync(cancellationToken);
        var body = $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"members[value eq \"{{userId}}\"].type","value":"Group"}]}
            """;

        // Act
        using var refused = await SendAsync(HttpMethod.Patch, "Groups/" + groupId, "binary", body, cancellationToken);

        // Assert
        await AssertStandardRefusalAsync(
            refused,
            "mutability",
            "The operation cannot modify the selected attribute.",
            cancellationToken);
    }

    private async Task<string> CreateStandardUserAsync(
        string path,
        JsonNode? value,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "binary",
            StandardUser(path, value),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);

        return Assert.IsType<string>(
            receipt
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private async Task<string> CreateStandardMemberAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "binary",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"member"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var user = await ReadAsync(created, cancellationToken);

        return Assert.IsType<string>(
            user
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private static string StaffGroupBody(
        string userId
    ) => new JsonObject
    {
        ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
        ["displayName"] = "Staff",
        ["members"] = new JsonArray(
            new JsonObject
            {
                ["value"] = userId,
                ["$ref"] = "Users/" + userId,
                ["type"] = "User",
            }),
    }.ToJsonString();

    private async Task<(string UserId, string GroupId)> CreateStaffGroupAsync(
        CancellationToken cancellationToken
    )
    {
        var userId = await CreateStandardMemberAsync(cancellationToken);
        using var grouped = await SendAsync(
            HttpMethod.Post,
            "Groups",
            "binary",
            StaffGroupBody(userId),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, grouped.StatusCode);
        using var group = await ReadAsync(grouped, cancellationToken);

        return (userId, Assert.IsType<string>(
            group
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false));
    }

    private static async Task AssertStandardRefusalAsync(
        HttpResponseMessage refused,
        string scimType,
        string detail,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            scimType,
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            detail,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }

    private static string StandardUser(
        string path,
        JsonNode? value
    )
    {
        var extension = path.StartsWith(StandardEnterprise + ":", StringComparison.Ordinal);
        var segments = (extension
            ? path[(StandardEnterprise.Length + 1)..]
            : path).Split('.');

        var leaf = segments.Length == 1
            ? Assert.IsType<JsonNode>(value, exactMatch: false)
            : new JsonObject { [segments[1]] = value };

        if (s_standardLists.Contains(segments[0]))
        {
            leaf = new JsonArray(leaf);
        }

        JsonObject user = new()
        {
            ["schemas"] = extension
                ? new JsonArray(ScimIdentitySchemas.User.Id, StandardEnterprise)
                : new JsonArray(ScimIdentitySchemas.User.Id),
            ["userName"] = "standard",
        };

        if (extension)
        {
            user[StandardEnterprise] = new JsonObject { [segments[0]] = leaf };
        }
        else
        {
            user[segments[0]] = leaf;
        }

        return user.ToJsonString();
    }

    private static string? StandardValue(
        JsonElement resource,
        string path
    )
    {
        var extension = path.StartsWith(StandardEnterprise + ":", StringComparison.Ordinal);
        var container = extension
            ? resource.GetProperty(StandardEnterprise)
            : resource;

        var segments = (extension
            ? path[(StandardEnterprise.Length + 1)..]
            : path).Split('.');

        var value = container.GetProperty(segments[0]);
        if (value.ValueKind == JsonValueKind.Array)
        {
            value = value
                .EnumerateArray()
                .Single();
        }

        return segments.Length == 1
            ? value.GetString()
            : value
                .GetProperty(segments[1])
                .GetString();
    }

    private async Task<string[]> StandardMatchesAsync(
        string path,
        string literal,
        string collection,
        CancellationToken cancellationToken
    )
    {
        var search = new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:SearchRequest"),
            ["filter"] = path + " eq " + JsonSerializer.Serialize(literal),
            ["startIndex"] = 1,
        };

        using var response = await SendAsync(
            HttpMethod.Post,
            collection + "/.search",
            "binary",
            search.ToJsonString(),
            cancellationToken);

        response.EnsureSuccessStatusCode();
        using var page = await ReadAsync(response, cancellationToken);

        return page.RootElement.TryGetProperty("Resources", out var items)
            ? items
                .EnumerateArray()
                .Select(item => Assert.IsType<string>(
                    item
                        .GetProperty("id")
                        .GetString(),
                    exactMatch: false))

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()
            : [];
    }
}
