using System.Text.Json;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchParserTests
{
    private const string Staff = "urn:example:staff";

    private const string Payroll = "urn:example:staff:payroll";

    private static readonly ScimResourceTypeDefinition s_staffAndPayroll = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Staff,
                    "Staff",
                    [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                false),
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Payroll,
                    "Payroll",
                    [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                false),
        ]);

    [Fact]
    public void ParseElement_EntraPathlessActiveInCoreAndExtension_ConvertsOnlyTheCoreValue()
    {
        // Arrange
        var type = new ScimResourceTypeDefinition(
            "User",
            "/Users",
            ScimIdentitySchemas.User,
            [
                new ScimSchemaExtension(
                    new ScimSchemaDefinition(
                        Staff,
                        "Staff",
                        [new ScimAttributeDefinition("active", ScimAttributeType.Text)]),
                    false),
            ]);

        // Act
        var operations = Parse(
            """
            {"op":"replace","value":{"active":"False","urn:example:staff":{"active":"False"}}}
            """,
            type,
            ScimCompatibilityProfile.Entra);

        // Assert
        var parsed = Assert.Single(operations);
        Assert.False(
            parsed
                .Assignments[0]
                .Value
                .GetBoolean());

        Assert.Equal(
            "False",
            parsed
                .Assignments[1]
                .Value
                .GetString());
    }

    [Theory]
    [InlineData("true")]
    public void ParseElement_EntraActiveStringSpellingTrue_AssignsTrue(
        string value
    )
    {
        // Arrange
        var operation = $$"""{"op":"repl\u0061ce","path":"active","value":"{{value}}"}""";

        // Act
        var result = Parse(operation, ScimIdentityResourceTypes.User, ScimCompatibilityProfile.Entra);

        // Assert
        Assert.True(
            result[0]
                .Assignments[0]
                .Value
                .GetBoolean());
    }

    [Theory]
    [InlineData("FaLsE")]
    [InlineData("FALSE")]
    public void ParseElement_EntraActiveStringSpellingFalse_AssignsFalse(
        string value
    )
    {
        // Arrange
        var operation = $$"""{"op":"repl\u0061ce","path":"active","value":"{{value}}"}""";

        // Act
        var result = Parse(operation, ScimIdentityResourceTypes.User, ScimCompatibilityProfile.Entra);

        // Assert
        Assert.False(
            result[0]
                .Assignments[0]
                .Value
                .GetBoolean());
    }

    [Theory]
    [InlineData("true")]
    [InlineData("FaLsE")]
    [InlineData("FALSE")]
    public void ParseElement_DefaultProfileActiveString_ThrowsInvalidValue(
        string value
    )
    {
        // Arrange
        var operation = $$"""{"op":"repl\u0061ce","path":"active","value":"{{value}}"}""";

        // Act
        var error = Record.Exception(() => Parse(operation, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Theory]
    [InlineData(" true")]
    [InlineData("")]
    [InlineData("yes")]
    [InlineData("fal\u017Fe")]
    public void ParseElement_EntraActiveStringThatIsNotABoolean_ThrowsScimProtocolException(
        string value
    )
    {
        // Arrange
        var operation = JsonSerializer.Serialize(
            new
            {
                op = "add",
                path = "active",
                value,
            });

        // Act
        var error = Record.Exception(() => Parse(
            operation,
            ScimIdentityResourceTypes.User,
            ScimCompatibilityProfile.Entra));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void ParseElement_EntraPathlessAssignmentWithQualifiedFields_ResolvesEveryDestination()
    {
        // Arrange
        const string operation = """
            {"op":"Add","value":{"ACTIVE":"True","name.familyName":"One","name.givenName":"Two",
            "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"department":"Accounts"}}}
            """;

        // Act
        var operations = Parse(operation, ScimIdentityResourceTypes.User, ScimCompatibilityProfile.Entra);

        // Assert
        var parsed = Assert.Single(operations);
        Assert.Equal(4, parsed.Assignments.Length);
        Assert.True(
            parsed
                .Assignments[0]
                .Value
                .GetBoolean());

        Assert.Equal(
            "familyName",
            Assert.IsType<ScimAttributeDefinition>(parsed.Assignments[1].Path.Child, exactMatch: false)
                .Name);

        Assert.Equal(
            "givenName",
            Assert.IsType<ScimAttributeDefinition>(parsed.Assignments[2].Path.Child, exactMatch: false)
                .Name);

        Assert.Equal(ScimIdentitySchemas.EnterpriseUser.Id, parsed.Assignments[3].Path.SchemaId);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void ParseElement_PathlessExtensionMemberNamingASiblingSchema_ThrowsInvalidPath(
        string operation
    )
    {
        // Arrange
        var malformed = $$$$"""{"op":"{{{{operation}}}}","value":{"urn:example:staff":"""
            + $$$$"""{"label":"staff","payroll:label":"payroll"}}}""";

        // Act
        var error = Record.Exception(() => Parse(malformed, s_staffAndPayroll));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("invalidPath", rejection.ScimType);
    }

    [Theory]
    [InlineData("add")]
    [InlineData("replace")]
    public void ParseElement_PathlessExtensionMembersUnderTheirOwnSchemas_ResolvesEachDeclaredSchema(
        string operation
    )
    {
        // Arrange
        var valid = $$$$"""{"op":"{{{{operation}}}}","value":{"urn:example:staff":"""
            + $$$$"""{"label":"staff"},"urn:example:staff:payroll:label":"payroll"}}""";

        // Act
        var parsed = Parse(valid, s_staffAndPayroll);

        // Assert
        var assignments = Assert.Single(parsed)
            .Assignments;

        Assert.Equal([Staff, Payroll], assignments.Select(item => item.Path.SchemaId));
    }

    [Fact]
    public void ParseElement_PathlessParentTogetherWithItsChild_ThrowsInvalidValue()
    {
        // Arrange
        const string operation = """{"op":"replace","value":{"name":{"familyName":"One"},"name.givenName":"Two"}}""";

        // Act
        var error = Record.Exception(() => Parse(operation, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Fact]
    public void ParseElement_PathlessDestinationNamedTwice_ThrowsWithoutScimType()
    {
        // Arrange
        const string operation =
            """{"op":"replace","value":{"active":true,"urn:ietf:params:scim:schemas:core:2.0:User:ACTIVE":true}}""";

        // Act
        var error = Record.Exception(() => Parse(operation, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Null(rejection.ScimType);
    }
}
