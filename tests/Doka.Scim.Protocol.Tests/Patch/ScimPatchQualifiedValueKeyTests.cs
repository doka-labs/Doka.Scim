using System.Collections.Immutable;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed class ScimPatchQualifiedValueKeyTests
{
    private const string Enterprise = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";

    private const string StoredUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"],"userName":"max",
        "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"employeeNumber":"Old","department":"Sales"}}
        """;

    public static TheoryData<string, ScimCompatibilityProfile> OperationsAndProfiles() => new()
    {
        { "add", ScimCompatibilityProfile.Default },
        { "replace", ScimCompatibilityProfile.Default },
        { "add", ScimCompatibilityProfile.Entra },
        { "replace", ScimCompatibilityProfile.Entra },
    };

    [Theory]
    [MemberData(nameof(OperationsAndProfiles))]
    public void ParseElement_PathlessValueKeyIsSchemaUrnPlusAttribute_TargetsTheExtensionAttribute(
        string op,
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var operation = $$$"""{"op":"{{{op}}}","value":{"{{{Enterprise}}}:employeeNumber":"Aklq"}}""";

        // Act
        var parsed = Parse(operation, profile);

        // Assert
        var assignment = Assert.Single(
            Assert.Single(parsed)
                .Assignments);

        Assert.Equal(Enterprise, assignment.Path.SchemaId);
        Assert.Equal("employeeNumber", assignment.Path.Parent.Name);
        Assert.Null(assignment.Path.Child);
        Assert.Equal("Aklq", assignment.Value.GetString());
    }

    [Theory]
    [MemberData(nameof(OperationsAndProfiles))]
    public void Apply_PathlessValueKeyIsSchemaUrnPlusAttribute_WritesOnlyThatExtensionAttribute(
        string op,
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        using var stored = JsonDocument.Parse(StoredUser);
        var operations = Parse($$$"""{"op":"{{{op}}}","value":{"{{{Enterprise}}}:employeeNumber":"Aklq"}}""", profile);

        // Act
        var result = ScimPatchApplicator.Apply(
            stored.RootElement,
            ScimIdentityResourceTypes.User,
            operations,
            new ScimFilterEvaluator());

        // Assert
        var extension = result.Resource.GetProperty(Enterprise);
        Assert.True(result.Changed);
        Assert.Equal(
            "Aklq",
            extension
                .GetProperty("employeeNumber")
                .GetString());

        Assert.Equal(
            "Sales",
            extension
                .GetProperty("department")
                .GetString());

        Assert.Equal(
            "max",
            result
                .Resource
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(OperationsAndProfiles))]
    public void ParseElement_PathlessValueKeyNamesUnknownExtensionAttribute_ThrowsInvalidPath(
        string op,
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var operation = $$$"""{"op":"{{{op}}}","value":{"{{{Enterprise}}}:unknownAttribute":"Aklq"}}""";

        // Act
        var error = Record.Exception(() => Parse(operation, profile));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("invalidPath", rejection.ScimType);
    }

    [Theory]
    [MemberData(nameof(OperationsAndProfiles))]
    public void ParseElement_PathIsOnlyTheExtensionSchemaUrn_ThrowsInvalidPath(
        string op,
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var operation = $$$"""{"op":"{{{op}}}","path":"{{{Enterprise}}}","value":{"employeeNumber":"Aklq"}}""";

        // Act
        var error = Record.Exception(() => Parse(operation, profile));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("invalidPath", rejection.ScimType);
    }

    private static ImmutableArray<ScimPatchOperation> Parse(
        string operation,
        ScimCompatibilityProfile profile
    )
    {
        using var document = JsonDocument.Parse(
            $$"""{"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[{{operation}}]}""");

        return ScimPatchParser.ParseElement(document.RootElement, ScimIdentityResourceTypes.User, profile);
    }
}
