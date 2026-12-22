namespace Doka.AspNetCore.Scim.Tests;

public sealed partial class SchemaDiscoveryTests
{
    private const string CoreUser = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string CoreGroup = "urn:ietf:params:scim:schemas:core:2.0:Group";

    [Theory]
    [InlineData(
        CoreUser,
        "id",
        true,
        true,
        "readOnly",
        "always",
        "server")]
    [InlineData(
        CoreUser,
        "externalId",
        false,
        true,
        "readWrite",
        "default",
        "none")]
    [InlineData(
        CoreGroup,
        "id",
        true,
        true,
        "readOnly",
        "always",
        "server")]
    public async Task GetSchema_CoreResourceSchema_ListsTheCommonAttributeWithTheCharacteristicsOfSection31(
        string schema,
        string name,
        bool required,
        bool caseExact,
        string mutability,
        string returned,
        string uniqueness
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetCoreSchemaAsync(schema, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var descriptor = AssertSingleNamed(body.RootElement.GetProperty("attributes"), name);
        Assert.Equal("string", Text(descriptor, "type"));
        Assert.False(
            descriptor
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.Equal(
            required,
            descriptor
                .GetProperty("required")
                .GetBoolean());

        Assert.Equal(caseExact, OptionalBoolean(descriptor, "caseExact"));
        Assert.Equal(mutability, Text(descriptor, "mutability"));
        Assert.Equal(returned, Text(descriptor, "returned"));
        Assert.Equal(uniqueness, OptionalText(descriptor, "uniqueness"));
    }

    [Theory]
    [InlineData(CoreUser)]
    [InlineData(CoreGroup)]
    public async Task GetSchema_CoreResourceSchema_ListsMetaAsReadOnlyWithCaseExactResourceTypeAndVersion(
        string schema
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await GetCoreSchemaAsync(schema, cancellationToken);
        using var body = await BodyAsync(response, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var meta = AssertSingleNamed(body.RootElement.GetProperty("attributes"), "meta");
        Assert.Equal("complex", Text(meta, "type"));
        Assert.Equal("readOnly", Text(meta, "mutability"));
        var children = meta
            .GetProperty("subAttributes")
            .EnumerateArray()
            .ToDictionary(child => RequiredText(child, "name"), StringComparer.Ordinal);

        Assert.Equal(
            ["created", "lastModified", "location", "resourceType", "version"],
            children
                .Keys
                .Order(StringComparer.Ordinal)
                .ToArray());

        Assert.All(children.Values, child => Assert.Equal("readOnly", Text(child, "mutability")));
        Assert.All(children.Values, child => Assert.Equal("default", Text(child, "returned")));
        Assert.True(OptionalBoolean(children["resourceType"], "caseExact"));
        Assert.True(OptionalBoolean(children["version"], "caseExact"));
        Assert.Equal("dateTime", Text(children["created"], "type"));
    }

    // WHY: The enterprise principal reads the User schema, the memberships principal the Group schema.
    private Task<HttpResponseMessage> GetCoreSchemaAsync(
        string schema,
        CancellationToken cancellationToken
    ) => schema == CoreGroup
        ? GetAsync("Schemas/" + schema + "?source=memberships", "memberships", cancellationToken)
        : GetAsync("Schemas/" + schema, "enterprise", cancellationToken);
}
