using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimUserAttributeHttpTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";

    [Theory]
    [InlineData("displayName", "string", "Name used when displaying the user.")]
    [InlineData("nickName", "string", "Informal name used to address the user.")]
    [InlineData("profileUrl", "reference", "URI of the user's online profile.")]
    [InlineData("title", "string", "Professional title of the user.")]
    [InlineData("userType", "string", "Classification of the relationship between the user and the organization.")]
    [InlineData("active", "boolean", "Administrative account status.")]
    public async Task GetUserSchema_SingularAttribute_PublishesItsTypeAndMeaning(
        string name,
        string type,
        string description
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var descriptor = Descriptor(await ReadUserSchemaAsync(host, cancellationToken), name);

        // Assert
        Assert.Equal(
            type,
            descriptor
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            description,
            descriptor
                .GetProperty("description")
                .GetString());

        Assert.False(
            descriptor
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.False(
            descriptor
                .GetProperty("required")
                .GetBoolean());

        Assert.Equal(
            "readWrite",
            descriptor
                .GetProperty("mutability")
                .GetString());
    }

    [Fact]
    public async Task PostUser_SingularAttributes_ReturnsEachSubmittedValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var created = await host.CreateUserAsync(
            "profiled",
            cancellationToken,
            """
            ,"displayName":"Ada Lovelace","nickName":"Ada","profileUrl":"https://login.example.com/ada",
             "title":"Analyst","userType":"Contractor-7","active":false
            """);

        var (storedStatus, stored) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users/"
            + created
                .GetProperty("id")
                .GetString(),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        Assert.Equal("Ada Lovelace", Text(stored, "displayName"));
        Assert.Equal("Ada", Text(stored, "nickName"));
        Assert.Equal("https://login.example.com/ada", Text(stored, "profileUrl"));
        Assert.Equal("Analyst", Text(stored, "title"));
        Assert.Equal("Contractor-7", Text(stored, "userType"));
        Assert.False(
            stored
                .GetProperty("active")
                .GetBoolean());
    }

    [Fact]
    public async Task PostUser_NickNameEqualToAnotherUsersUserName_CreatesTheUserWithoutUsingItAsUserName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        await host.CreateUserAsync("ada", cancellationToken, ""","nickName":"shared" """);

        // Act
        var second = await host.CreateUserAsync("lovelace", cancellationToken, ""","nickName":"ada" """);
        var third = await host.CreateUserAsync("byron", cancellationToken, ""","nickName":"shared" """);
        var (byNickNameStatus, byNickName) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=" + Uri.EscapeDataString("userName eq \"shared\""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, byNickNameStatus);
        Assert.Equal("lovelace", Text(second, "userName"));
        Assert.Equal("byron", Text(third, "userName"));
        Assert.Equal(
            0,
            byNickName
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData(""","profileUrl":"not a URI" """)]
    [InlineData(""","profileUrl":7""")]
    [InlineData(""","active":"false" """)]
    [InlineData(""","active":0""")]
    [InlineData(""","title":["Analyst"]""")]
    [InlineData(""","nickName":{"value":"Ada"}""")]
    public async Task PostUser_SingularAttributeOutsideItsDeclaredForm_Returns400InvalidValueWithoutEffect(
        string member
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"rejected"{{member}}}""");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        AssertError(error, "invalidValue", "The resource does not satisfy its schema.");
        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
    }

    [Theory]
    [InlineData("photos", "value", "reference", "URI of the image file depicting the user.")]
    [InlineData("entitlements", "value", "string", "Entitlement associated with this entry.")]
    [InlineData("roles", "value", "string", "Role associated with this entry.")]
    [InlineData("addresses", "formatted", "string", "Mailing address formatted for display or delivery.")]
    [InlineData(
        "addresses",
        "streetAddress",
        "string",
        "Street address, including building, street and delivery details.")]
    [InlineData("addresses", "locality", "string", "City or locality of the address.")]
    [InlineData("addresses", "region", "string", "State, province or region of the address.")]
    [InlineData("addresses", "postalCode", "string", "Postal or ZIP code of the address.")]
    [InlineData("addresses", "country", "string", "Country in ISO 3166-1 alpha-2 format.")]
    public async Task GetUserSchema_MultiValuedAttributeMember_IsOptionalWithItsTypeAndMeaning(
        string attribute,
        string member,
        string type,
        string description
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var list = Descriptor(await ReadUserSchemaAsync(host, cancellationToken), attribute);

        // Assert
        var child = Assert.Single(
            list
                .GetProperty("subAttributes")
                .EnumerateArray(),
            entry => entry
                .GetProperty("name")
                .ValueEquals(member));

        Assert.True(
            list
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.Equal(
            type,
            child
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            description,
            child
                .GetProperty("description")
                .GetString());

        Assert.False(
            child
                .GetProperty("required")
                .GetBoolean());
    }

    [Fact]
    public async Task GetUserSchema_Groups_IsAReadOnlyListOfGroupReferences()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var groups = Descriptor(await ReadUserSchemaAsync(host, cancellationToken), "groups");

        // Assert
        Assert.True(
            groups
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.Equal(
            "readOnly",
            groups
                .GetProperty("mutability")
                .GetString());

        Assert.All(
            groups
                .GetProperty("subAttributes")
                .EnumerateArray(),
            child => Assert.Equal(
                "readOnly",
                child
                    .GetProperty("mutability")
                    .GetString()));
    }

    [Fact]
    public async Task PatchUser_Groups_Returns400MutabilityAndKeepsTheMembership()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var user = Id(await host.CreateUserAsync("member", cancellationToken));
        var other = Id(await host.CreateUserAsync("other", cancellationToken));
        var group = Id(
            await host.ReadAsync(
                HttpMethod.Post,
                "/Groups",
                HttpStatusCode.Created,
                cancellationToken,
                $$"""
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"team",
                 "members":[{"value":"{{user}}"}]}
                """));

        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + other,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],
             "Operations":[{"op":"add","path":"groups","value":[{"value":"{{group}}"}]}]}
            """);

        var (storedStatus, stored) = await host.AnswerAsync(HttpMethod.Get, "/Groups/" + group, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        AssertError(error, "mutability", "The operation cannot modify the selected attribute.");
        Assert.Equal(
            [user],
            stored
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("value")
                    .GetString()));

        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Fact]
    public async Task PatchGroup_AddedMember_AppearsInTheUsersGroups()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var user = Id(await host.CreateUserAsync("member", cancellationToken));
        var group = Id(
            await host.ReadAsync(
                HttpMethod.Post,
                "/Groups",
                HttpStatusCode.Created,
                cancellationToken,
                """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"team"}"""));

        // Act
        var (patchStatus, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Groups/" + group,
            cancellationToken,
            $$"""
            {"schemas":["{{PatchSchema}}"],
             "Operations":[{"op":"add","path":"members","value":[{"value":"{{user}}"}]}]}
            """);

        var (storedStatus, stored) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchStatus);
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        Assert.Equal(
            group,
            Assert
                .Single(
                    stored
                        .GetProperty("groups")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    private static async Task<JsonElement> ReadUserSchemaAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => await host.ReadAsync(HttpMethod.Get, "/Schemas/" + UserSchema, HttpStatusCode.OK, cancellationToken);

    private static JsonElement Descriptor(
        JsonElement schema,
        string name
    ) => schema
        .GetProperty("attributes")
        .EnumerateArray()
        .Single(entry => entry
            .GetProperty("name")
            .ValueEquals(name));

    private static string Id(
        JsonElement resource
    ) => Assert.IsType<string>(
        resource
            .GetProperty("id")
            .GetString(),
        exactMatch: false);

    private static string? Text(
        JsonElement resource,
        string name
    ) => resource
        .GetProperty(name)
        .GetString();

    private static void AssertError(
        JsonElement error,
        string scimType,
        string detail
    )
    {
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "400",
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            scimType,
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            detail,
            error
                .GetProperty("detail")
                .GetString());
    }
}
