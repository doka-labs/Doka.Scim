using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Importing;
using Doka.Scim.Protocol.Rest;

namespace Doka.Scim.Protocol.Tests.Rest;

public sealed class ScimRestListQueryTests
{
    private const string StaffSchema = "urn:example:params:scim:schemas:extension:staff:2.0:User";

    private static readonly ScimResourceTypeDefinition s_staffUser = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    StaffSchema,
                    "Staff",
                    [
                        new ScimAttributeDefinition("level", ScimAttributeType.WholeNumber),
                        new ScimAttributeDefinition("share", ScimAttributeType.FractionalNumber),
                    ]),
                false),
        ]);

    private static ScimRestResource Resource => new(
        new ScimImportMap(
            s_staffUser,
            [
                new ScimImportField(["number"], new ScimFilterPath(null, "externalId", null)),
                new ScimImportField(["enabled"], new ScimFilterPath(null, "active", null)),
                new ScimImportField(["level"], new ScimFilterPath(StaffSchema, "level", null)),
                new ScimImportField(["share"], new ScimFilterPath(StaffSchema, "share", null)),
                new ScimImportField(["name", "first"], new ScimFilterPath(null, "name", "givenName")),
            ]),
        ["number"],
        new ScimFilterPath(null, "externalId", null));

    [Theory]
    [InlineData("level", "3", StaffSchema + ":level eq 3")]
    [InlineData("share", "0.5", StaffSchema + ":share eq 0.5")]
    [InlineData("enabled", "true", "active eq true")]
    [InlineData("name.first", "Ann", "name.givenName eq \"Ann\"")]
    public void Build_FieldOfAType_ComparesTheLiteralOfThatType(
        string field,
        string value,
        string filter
    )
    {
        // Act
        var query = ScimRestListQuery.Build(Resource, [KeyValuePair.Create(field, value)], (_, _) => true);

        // Assert
        Assert.Equal(filter, Value(query, "filter"));
    }

    [Theory]
    [InlineData("level", "three")]
    [InlineData("level", "true")]
    [InlineData("enabled", "yes")]
    public void Build_TextAnAttributeOfAnotherTypeCannotHold_ComparesItAsAString(
        string field,
        string value
    )
    {
        // Act
        var query = ScimRestListQuery.Build(Resource, [KeyValuePair.Create(field, value)], (_, _) => true);

        // Assert
        Assert.EndsWith(" eq \"" + value + "\"", Value(query, "filter"), StringComparison.Ordinal);
    }

    [Fact]
    public void Build_WithoutParameters_AsksForTheFirstCursorPage()
    {
        // Act
        var query = ScimRestListQuery.Build(Resource, [], (_, _) => true);

        // Assert
        Assert.Equal([KeyValuePair.Create("cursor", string.Empty)], query);
    }

    private static string? Value(
        KeyValuePair<string, string>[] query,
        string name
    ) => query
        .Where(pair => pair.Key == name)
        .Select(pair => pair.Value)
        .SingleOrDefault();
}
