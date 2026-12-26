using System.Text.Json;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

/// <summary>The forms in which Entra ID names the manager of a user in a PATCH.</summary>
public sealed partial class ScimPatchApplicatorTests
{
    private const string ManagerUrn = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";

    private const string ManagedUser = $$$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{{ManagerUrn}}}"],"userName":"ada",
         "{{{ManagerUrn}}}":{"manager":{"value":"A","$ref":"https://unit.example/scim/Users/A"} } }
        """;

    private const string UnmanagedUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada"}
        """;

    private const string ListedManager = """[{"$ref":"https://unit.example/scim/Users/B","value":"B"}]""";

    private const string FullManager = """{"$ref":"https://unit.example/scim/Users/B","value":"B"}""";

    public static TheoryData<string, string> EntraManagerForms { get; } = new()
    {
        { $$"""{"op":"Add","path":"manager","value":{{ListedManager}} }""", FullManager },
        { $$"""{"op":"Replace","path":"Manager","value":{{FullManager}} }""", FullManager },
        { """{"op":"Add","path":"manager","value":"B"}""", """{"value":"B"}""" },
        { $$"""{"op":"Replace","path":"{{ManagerUrn}}:manager","value":"B"}""", """{"value":"B"}""" },
        { $$"""{"op":"Add","path":"{{ManagerUrn}}:manager","value":{{ListedManager}} }""", FullManager },
        { $$"""{"op":"replace","value":{"{{ManagerUrn}}:manager":"B"} }""", """{"value":"B"}""" },
        { $$"""{"op":"add","value":{"{{ManagerUrn}}":{"manager":"B"} } }""", """{"value":"B"}""" },
    };

    public static TheoryData<string> EntraManagerOperations { get; } =
        new(EntraManagerForms.Select(static row => row.Data.Item1));

    public static TheoryData<string, string> InvalidManagerForms { get; } = new()
    {
        { """{"op":"Add","path":"manager","value":""}""", "invalidValue" },
        { """{"op":"Add","path":"manager","value":[]}""", "invalidValue" },
        { """{"op":"Add","path":"manager","value":["B"]}""", "invalidValue" },
        { """{"op":"Add","path":"manager","value":[{"value":"B"},{"value":"C"}]}""", "invalidValue" },
        { """{"op":"Add","path":"manager","value":7}""", "invalidValue" },
        { """{"op":"Add","path":"department","value":"Sales"}""", "invalidPath" },
    };

    [Theory]
    [MemberData(nameof(EntraManagerForms))]
    public void Apply_EntraManagerForm_StoresTheManagerObject(
        string operation,
        string expected
    )
    {
        // Act
        var assigned = ApplyManager(UnmanagedUser, operation, ScimCompatibilityProfile.Entra);
        var changed = ApplyManager(ManagedUser, operation, ScimCompatibilityProfile.Entra);

        // Assert
        Assert.True(JsonElement.DeepEquals(JsonElement.Parse(expected), Manager(assigned)));
        Assert.True(JsonElement.DeepEquals(JsonElement.Parse(expected), Manager(changed)));
    }

    [Theory]
    [MemberData(nameof(EntraManagerOperations))]
    public void Apply_EntraManagerFormOutsideTheProfile_IsRejected(
        string operation
    )
    {
        // Act
        var defaults = Record.Exception(() => ApplyManager(ManagedUser, operation, ScimCompatibilityProfile.Default));
        var okta = Record.Exception(() => ApplyManager(ManagedUser, operation, ScimCompatibilityProfile.Okta));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(defaults)
                .Status);

        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(okta)
                .Status);
    }

    [Theory]
    [MemberData(nameof(InvalidManagerForms))]
    public void Apply_OtherFormUnderTheEntraProfile_IsRejected(
        string operation,
        string expected
    )
    {
        // Act
        var error = Record.Exception(() => ApplyManager(ManagedUser, operation, ScimCompatibilityProfile.Entra));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal(expected, rejection.ScimType);
    }

    [Fact]
    public void ParseElement_TypeWithoutTheEnterpriseExtension_RejectsTheEntraPath()
    {
        // Arrange
        var type = new ScimResourceTypeDefinition("User", "/Users", ScimIdentitySchemas.User);

        // Act
        var error = Record.Exception(() => Parse(
            type,
            """{"op":"Add","path":"manager","value":"B"}""",
            ScimCompatibilityProfile.Entra));

        // Assert
        Assert.Equal(
            "invalidPath",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Fact]
    public void Apply_EntraRemovalOfTheUnqualifiedManager_RemovesIt()
    {
        // Act
        var result = ApplyManager(ManagedUser, """{"op":"Remove","path":"manager"}""", ScimCompatibilityProfile.Entra);

        // Assert
        Assert.True(result.Changed);
        Assert.DoesNotContain("manager", result.Resource.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public void ParseElement_ManagerAttributeOfTheBaseSchema_KeepsItsMeaningUnderTheEntraProfile()
    {
        // Arrange
        var type = new ScimResourceTypeDefinition(
            "Employee",
            "/Employees",
            new ScimSchemaDefinition(
                "urn:example:employee",
                "Employee",
                [new ScimAttributeDefinition("manager", ScimAttributeType.Text)]),
            [new ScimSchemaExtension(ScimIdentitySchemas.EnterpriseUser, false)]);

        // Act
        var operations = Parse(type, """{"op":"Add","path":"manager","value":"B"}""", ScimCompatibilityProfile.Entra);

        // Assert
        var assignment = Assert.Single(
            Assert.Single(operations)
                .Assignments);

        Assert.Equal("urn:example:employee", assignment.Path.SchemaId);
        Assert.Equal(JsonValueKind.String, assignment.Value.ValueKind);
    }

    private static ScimPatchResult ApplyManager(
        string user,
        string operation,
        ScimCompatibilityProfile profile
    ) => Apply(user, ScimIdentityResourceTypes.User, operation, profile);

    private static JsonElement Manager(
        ScimPatchResult result
    ) => result
        .Resource
        .GetProperty(ManagerUrn)
        .GetProperty("manager");
}
