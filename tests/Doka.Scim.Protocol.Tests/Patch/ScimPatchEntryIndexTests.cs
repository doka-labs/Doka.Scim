using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed class ScimPatchEntryIndexTests
{
    private static readonly ScimAttributeDefinition s_emails = Field(ScimIdentitySchemas.User, "emails");

    private static readonly ScimAttributeDefinition s_keys = new(
        "keys",
        ScimAttributeType.Complex,
        multiValued: true,
        subAttributes:
        [
            new ScimAttributeDefinition("name", ScimAttributeType.Text),
            new ScimAttributeDefinition("password", ScimAttributeType.Text),
            new ScimAttributeDefinition("stamp", ScimAttributeType.Text, mutability: ScimMutability.ReadOnly),
        ]);

    [Theory]
    [InlineData(100)]
    [InlineData(1000)]
    [InlineData(2000)]
    public void Candidates_DistinctEntriesAddedOneByOne_StayWithinOnePerEntry(
        int count
    )
    {
        // Arrange
        var index = Index(s_emails);
        var candidates = 0;

        // Act
        for (var number = 0; number < count; number++)
        {
            var email = Email("work", $"user{number}@example.com");
            candidates += index
                .Candidates(Element(email))
                .Count();

            index.Add(JsonNode.Parse(email));
        }

        // Assert
        Assert.InRange(candidates, 0, count);
    }

    [Theory]
    [InlineData("""{"type":"work","value":"a@example.com"}""", 0)]
    [InlineData("""{"TYPE":"WORK","Value":"A@example.com"}""", 0)]
    [InlineData("""{"type":"home","value":"a@example.com"}""", 1)]
    [InlineData("""{"value":"a@example.com","type":null}""", 2)]
    public void Candidates_EntryOfTheList_ContainItsPosition(
        string input,
        int position
    )
    {
        // Arrange
        var index = Index(
            s_emails,
            Email("work", "a@example.com"),
            Email("home", "a@example.com"),
            """{"value":"a@example.com"}""");

        // Act
        var candidates = index.Candidates(Element(input));

        // Assert
        Assert.Contains(position, candidates);
    }

    [Fact]
    public void Candidates_RepeatedEntriesOfTheList_KeepTheirOrder()
    {
        // Arrange
        var index = Index(s_keys, """{"name":"a"}""", """{"name":"b"}""", """{"name":"A"}""");

        // Act
        var candidates = index.Candidates(Element("""{"name":"a"}"""));

        // Assert
        Assert.Equal([0, 2], candidates);
    }

    [Fact]
    public void Candidates_StoredReadOnlySubAttribute_LeavesTheEntryACandidate()
    {
        // Arrange
        var index = Index(s_keys, """{"name":"a","stamp":"server"}""");

        // Act
        var candidates = index.Candidates(Element("""{"name":"a"}"""));

        // Assert
        Assert.Equal([0], candidates);
    }

    // WHY: Entries that differ only in a password share a key, so the full comparison decides between them.
    [Fact]
    public void Candidates_EntriesThatDifferOnlyInAPassword_ShareAKey()
    {
        // Arrange
        var index = Index(s_keys, """{"name":"a","password":"one"}""", """{"name":"a","password":"two"}""");

        // Act
        var candidates = index.Candidates(Element("""{"name":"a","password":"three"}"""));

        // Assert
        Assert.Equal([0, 1], candidates);
    }

    [Theory]
    [InlineData("""{"name":5}""")]
    [InlineData("""{"stamp":"client"}""")]
    public void Candidates_ValueTheClientMayNotSend_ListEveryEntry(
        string input
    )
    {
        // Arrange
        var index = Index(s_keys, """{"name":"a"}""", """{"name":"b"}""");

        // Act
        var candidates = index.Candidates(Element(input));

        // Assert
        Assert.Equal([0, 1], candidates);
    }

    private static ScimPatchEntryIndex Index(
        ScimAttributeDefinition field,
        params string[] entries
    ) => new(
        field,
        new ScimFilterEvaluator(),
        new JsonArray(
            entries
                .Select(entry => JsonNode.Parse(entry))
                .ToArray()));

    private static string Email(
        string type,
        string value
    ) => JsonSerializer.Serialize(
        new
        {
            type,
            value,
        });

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
