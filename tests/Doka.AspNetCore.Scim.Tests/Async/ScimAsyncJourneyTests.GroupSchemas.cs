namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private static readonly string[] s_groupFields = ["$ref", "display", "type", "value"];
    private static readonly string[] s_membershipTypes = ["direct", "indirect"];
    private static readonly string[] s_inheritedGroupTypes = ["User", "Device", "EndpointApp"];

    private static readonly (string Name, string Type)[] s_groupFieldTypes =
    [
        ("$ref", "reference"),
        ("display", "string"),
        ("type", "string"),
        ("value", "string"),
    ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string, string> InheritedGroupSubAttributes { get; } = new(
        s_inheritedGroupTypes.SelectMany(type => s_groupFieldTypes.Select(field => (type, field.Name, field.Type))));

    [Theory]
    [InlineData("User")]
    [InlineData("Device")]
    [InlineData("EndpointApp")]
    public async Task GetSchema_InheritedGroups_PublishesAnOptionalReadOnlyComplexList(
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var groups = await ReadInheritedGroupsAsync(type, cancellationToken);

        // Assert
        Assert.Equal(
            "complex",
            groups
                .GetProperty("type")
                .GetString());

        Assert.True(
            groups
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.False(
            groups
                .GetProperty("required")
                .GetBoolean());

        Assert.Equal(
            "readOnly",
            groups
                .GetProperty("mutability")
                .GetString());

        Assert.Equal(
            "default",
            groups
                .GetProperty("returned")
                .GetString());

        Assert.False(groups.TryGetProperty("uniqueness", out _));
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Device")]
    [InlineData("EndpointApp")]
    public async Task GetSchema_InheritedGroups_PublishesTheFourGroupSubAttributes(
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var groups = await ReadInheritedGroupsAsync(type, cancellationToken);

        // Assert
        Assert.Equal(
            s_groupFields,
            groups
                .GetProperty("subAttributes")
                .EnumerateArray()
                .Select(attr => attr
                    .GetProperty("name")
                    .GetString())
                .Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(InheritedGroupSubAttributes))]
    public async Task GetSchema_InheritedGroupSubAttribute_IsAnOptionalReadOnlySingleValue(
        string type,
        string name,
        string wireType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var attr = FindGroupSubAttribute(await ReadInheritedGroupsAsync(type, cancellationToken), name);

        // Assert
        Assert.False(
            attr
                .GetProperty("required")
                .GetBoolean());

        Assert.Equal(
            "readOnly",
            attr
                .GetProperty("mutability")
                .GetString());

        Assert.Equal(
            "default",
            attr
                .GetProperty("returned")
                .GetString());

        Assert.Equal(
            "none",
            attr
                .GetProperty("uniqueness")
                .GetString());

        Assert.False(
            attr
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.Equal(
            name is "$ref" or "value",
            attr
                .GetProperty("caseExact")
                .GetBoolean());

        Assert.Equal(
            wireType,
            attr
                .GetProperty("type")
                .GetString());
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Device")]
    [InlineData("EndpointApp")]
    public async Task GetSchema_InheritedGroupReference_ReferencesOnlyGroups(
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var reference = FindGroupSubAttribute(await ReadInheritedGroupsAsync(type, cancellationToken), "$ref");

        // Assert
        Assert.Equal(
            "Group",
            Assert
                .Single(
                    reference
                        .GetProperty("referenceTypes")
                        .EnumerateArray())
                .GetString());
    }

    [Theory]
    [InlineData("User")]
    [InlineData("Device")]
    [InlineData("EndpointApp")]
    public async Task GetSchema_InheritedGroupType_ListsDirectAndIndirect(
        string type
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var membership = FindGroupSubAttribute(await ReadInheritedGroupsAsync(type, cancellationToken), "type");

        // Assert
        Assert.Equal(
            s_membershipTypes,
            membership
                .GetProperty("canonicalValues")
                .EnumerateArray()
                .Select(value => value.GetString())
                .Order(StringComparer.Ordinal));
    }

    private static JsonElement FindGroupSubAttribute(
        JsonElement groups,
        string name
    ) => groups
        .GetProperty("subAttributes")
        .EnumerateArray()
        .Single(attr => attr
            .GetProperty("name")
            .ValueEquals(name));

    private async Task<JsonElement> ReadInheritedGroupsAsync(
        string type,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(
            HttpMethod.Get,
            "Schemas/urn:ietf:params:scim:schemas:core:2.0:" + type,
            cancellationToken);

        return (await ReadAsync(response, cancellationToken))
            .GetProperty("attributes")
            .EnumerateArray()
            .Single(attr => attr
                .GetProperty("name")
                .ValueEquals("groups"));
    }
}
