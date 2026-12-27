using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed class ScimValueEqualityTests
{
    private static readonly ScimAttributeDefinition s_words = new("words", ScimAttributeType.Text, multiValued: true);

    private static readonly ScimAttributeDefinition s_codes = new(
        "codes",
        ScimAttributeType.Text,
        multiValued: true,
        caseExact: true);

    private static readonly ScimAttributeDefinition s_accounts = new(
        "accounts",
        ScimAttributeType.Complex,
        multiValued: true,
        subAttributes: [new ScimAttributeDefinition("userName", ScimAttributeType.Text)]);

    [Theory]
    [InlineData(100)]
    [InlineData(1000)]
    [InlineData(2000)]
    public void Equal_ReversedEmailsOfOneTypeInAnotherSpelling_AreTheSameList(
        int count
    )
    {
        // Arrange
        var stored = Emails(Enumerable.Range(0, count), "user");
        var sent = Emails(
            Enumerable
                .Range(0, count)
                .Reverse(),
            "USER");

        // Act
        var equal = Equal(Field(ScimIdentitySchemas.User, "emails"), stored, sent);

        // Assert
        Assert.True(equal);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(1000)]
    [InlineData(2000)]
    public void Equal_ReversedEmailsWithOneOtherValue_AreAnotherList(
        int count
    )
    {
        // Arrange
        var stored = Emails(Enumerable.Range(0, count), "user");
        var sent = Emails(
            Enumerable
                .Range(1, count)
                .Reverse(),
            "user");

        // Act
        var equal = Equal(Field(ScimIdentitySchemas.User, "emails"), stored, sent);

        // Assert
        Assert.False(equal);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(1000)]
    [InlineData(2000)]
    public void Equal_ReversedGroupMembers_AreTheSameList(
        int count
    )
    {
        // Arrange
        var members = Enumerable
            .Range(0, count)
            .Select(number => new
            {
                value = $"id-{number}",
                type = "User",
                display = $"User {number}",
            })
            .ToArray();

        // Act
        var equal = Equal(
            Field(ScimIdentitySchemas.Group, "members"),
            JsonSerializer.SerializeToElement(members),
            JsonSerializer.SerializeToElement(members.Reverse()));

        // Assert
        Assert.True(equal);
    }

    [Theory]
    [InlineData("""["a","a","b"]""", """["b","A","a"]""", true)]
    [InlineData("""["a","a","b"]""", """["a","b","b"]""", false)]
    [InlineData("""["a","b"]""", """["a","b","b"]""", false)]
    [InlineData("""["\u00e9","b"]""", """["b","e\u0301"]""", true)]
    public void Equal_ListWithRepeatedValues_ComparesHowOftenEachOccurs(
        string stored,
        string sent,
        bool expected
    )
    {
        // Act
        var equal = Equal(s_words, Element(stored), Element(sent));

        // Assert
        Assert.Equal(expected, equal);
    }

    [Theory]
    [InlineData("""["a","b"]""", """["b","a"]""", true)]
    [InlineData("""["a","b"]""", """["B","a"]""", false)]
    public void Equal_CaseExactList_DistinguishesTheCase(
        string stored,
        string sent,
        bool expected
    )
    {
        // Act
        var equal = Equal(s_codes, Element(stored), Element(sent));

        // Assert
        Assert.Equal(expected, equal);
    }

    [Fact]
    public void Equal_SameValueWithAnotherDisplay_IsAnotherList()
    {
        // Arrange
        const string stored = """[{"value":"a@example.com","display":"A"},{"value":"b@example.com"}]""";
        const string sent = """[{"value":"b@example.com"},{"value":"a@example.com","display":"B"}]""";

        // Act
        var equal = Equal(Field(ScimIdentitySchemas.User, "emails"), Element(stored), Element(sent));

        // Assert
        Assert.False(equal);
    }

    // WHY: Only userName of the core User has a preparation of its own. A list element with a sub-attribute of that
    // name still needs a key, or a long list falls back to pairwise comparison.
    [Fact]
    public void ScalarHash_SubAttributeNamedUserName_SeparatesUnlikeValues()
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator();
        Assert.True(s_accounts.TryGetSubAttribute("userName", out var name));

        // Act
        var hashes = Enumerable
            .Range(0, 100)
            .Select(number => evaluator.ScalarHash(name, JsonSerializer.SerializeToElement($"user{number}")))
            .Distinct()
            .Count();

        // Assert
        Assert.NotEqual(1, hashes);
    }

    [Fact]
    public void ScalarHash_UserNameOfTheCoreUser_FormsNoKey()
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator();

        // Act
        var hash = evaluator.ScalarHash(Field(ScimIdentitySchemas.User, "userName"), Element("\"alice\""));

        // Assert
        Assert.Equal(0, hash);
    }

    private static bool Equal(
        ScimAttributeDefinition field,
        JsonElement stored,
        JsonElement sent
    ) => ScimValueEquality.Equal(field, stored, sent, new ScimFilterEvaluator());

    private static JsonElement Emails(
        IEnumerable<int> numbers,
        string name
    ) => JsonSerializer.SerializeToElement(
        numbers.Select(number => new
        {
            type = "work",
            value = $"{name}{number}@example.com",
        }));

    private static JsonElement Element(
        string json
    ) => JsonSerializer.Deserialize<JsonElement>(json);

    private static ScimAttributeDefinition Field(
        ScimSchemaDefinition schema,
        string name
    ) => schema.TryGetAttribute(name, out var field)
        ? field
        : throw new InvalidOperationException("The schema declares no attribute " + name + ".");
}
