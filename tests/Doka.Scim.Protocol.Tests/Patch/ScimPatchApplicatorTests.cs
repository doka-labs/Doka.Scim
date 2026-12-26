using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed partial class ScimPatchApplicatorTests
{
    private const string Group = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Team",
         "members":[{"value":"A","display":"Original"},{"value":"B"},{"value":"C"},{"value":"a"}]}
        """;

    private const string User = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"max","active":true,
         "emails":[{"type":"work","value":"a","primary":true},{"type":"home","value":"b"}]}
        """;

    [Fact]
    public void Apply_NullAddToASelectionMatchingNoEntry_ThrowsNoTarget()
    {
        // Arrange
        const string operation = """{"op":"add","path":"emails[type eq \"absent\"]","value":null}""";

        // Act
        var error = Record.Exception(() => Apply(User, ScimIdentityResourceTypes.User, operation));

        // Assert
        var missing = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("noTarget", missing.ScimType);
    }

    [Fact]
    public void Apply_NullAddToTheChildOfASelectedEntry_RemovesOnlyThatChild()
    {
        // Arrange
        const string operation = """{"op":"add","path":"emails[type eq \"work\"].value","value":null}""";

        // Act
        var selected = Apply(User, ScimIdentityResourceTypes.User, operation);

        // Assert
        Assert.False(
            selected
                .Resource
                .GetProperty("emails")[0]
                .TryGetProperty("value", out _));

        Assert.Equal(
            "b",
            selected
                .Resource
                .GetProperty("emails")[1]
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"emails","value":null}""")]
    [InlineData("""{"op":"remove","path":"emails"}""")]
    public void Apply_NullReplaceOrRemoveOfAWholeList_RemovesTheList(
        string operation
    )
    {
        // Act
        var cleared = Apply(User, ScimIdentityResourceTypes.User, operation);

        // Assert
        Assert.False(cleared.Resource.TryGetProperty("emails", out _));
    }

    [Fact]
    public void Apply_FailureInALaterOperation_LeavesTheOriginalResourceUnchanged()
    {
        // Arrange
        var original = Element(User);
        var operations = Parse(
            ScimIdentityResourceTypes.User,
            """
            {"op":"replace","path":"password","value":"transient"},
            {"op":"replace","path":"active","value":false},
            {"op":"replace","path":"emails[type eq \"absent\"].value","value":"new"}
            """);

        // Act
        var error = Record.Exception(() => ScimPatchApplicator.Apply(
            original,
            ScimIdentityResourceTypes.User,
            operations,
            new ScimFilterEvaluator()));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("noTarget", rejection.ScimType);
        Assert.True(
            original
                .GetProperty("active")
                .GetBoolean());

        Assert.False(original.TryGetProperty("password", out _));
    }

    [Fact]
    public void Apply_ReplaceOfAComplexAttribute_PreservesItsUnspecifiedChildren()
    {
        // Arrange
        const string operations = """
            {"op":"add","path":"name","value":{"givenName":"Max","familyName":"One"}},
            {"op":"replace","path":"name","value":{"givenName":"Robin"}}
            """;

        // Act
        var result = Apply(User, ScimIdentityResourceTypes.User, operations);

        // Assert
        Assert.Equal(
            "One",
            result
                .Resource
                .GetProperty("name")
                .GetProperty("familyName")
                .GetString());

        Assert.Equal(
            "Robin",
            result
                .Resource
                .GetProperty("name")
                .GetProperty("givenName")
                .GetString());
    }

    [Fact]
    public void Apply_ReplaceOfAComplexAttributeWithAnUnsetChild_AddsItAndKeepsTheOthers()
    {
        // Arrange
        const string operations = """
            {"op":"add","path":"name","value":{"givenName":"Max","familyName":"One"}},
            {"op":"replace","path":"name","value":{"givenName":"Robin","middleName":"Lee"}}
            """;

        // Act
        var result = Apply(User, ScimIdentityResourceTypes.User, operations);

        // Assert
        var name = result.Resource.GetProperty("name");

        Assert.Equal("""{"familyName":"One","givenName":"Robin","middleName":"Lee"}""", Sorted(name));
    }

    [Theory]
    [InlineData("""{"op":"remove","path":"userName"}""")]
    [InlineData("""{"op":"replace","path":"groups","value":[]}""")]
    public void Apply_RemovalOfARequiredOrChangeOfAReadOnlyTarget_ThrowsMutability(
        string operation
    )
    {
        // Act
        var error = Record.Exception(() => Apply(User, ScimIdentityResourceTypes.User, operation));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", rejection.ScimType);
    }

    [Theory]
    [InlineData("""{"op":"remove","path":"name.familyName"}""")]
    [InlineData("""{"op":"remove","path":"emails[type eq \"absent\"]"}""")]
    public void Apply_RemovalOfAnAbsentOptionalTarget_ReportsNoChange(
        string operation
    )
    {
        // Act
        var result = Apply(User, ScimIdentityResourceTypes.User, operation);

        // Assert
        Assert.False(result.Changed);
    }

    [Fact]
    public void Apply_PasswordReplacement_KeepsTheValueOutOfTheResourceAndTheSerializedResult()
    {
        // Arrange
        const string operation = """{"op":"replace","path":"password","value":"transient"}""";

        // Act
        var result = Apply(User, ScimIdentityResourceTypes.User, operation);

        // Assert
        Assert.Equal(
            "transient",
            Assert
                .Single(result.GetWriteOnlyValues())
                .GetValue()
                .GetString());

        Assert.DoesNotContain("transient", result.Resource.GetRawText());
        Assert.DoesNotContain("transient", JsonSerializer.Serialize(result));
    }

    [Fact]
    public void Apply_AssignmentToAnAttributeOfAMissingExtension_CreatesTheExtension()
    {
        // Arrange
        const string operation = """
            {"op":"add","path":"urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department",
            "value":"Research"}
            """;

        // Act
        var result = Apply(User, ScimIdentityResourceTypes.User, operation);

        // Assert
        var extension = ScimIdentitySchemas.EnterpriseUser.Id;
        Assert.Contains(
            result
                .Resource
                .GetProperty("schemas")
                .EnumerateArray(),
            id => id.ValueEquals(extension));

        Assert.Equal(
            "Research",
            result
                .Resource
                .GetProperty(extension)
                .GetProperty("department")
                .GetString());
    }

    [Fact]
    public void Apply_EquivalentTypeAndValueBeforeALaterRemoval_ThrowsInvalidValue()
    {
        // Arrange
        const string operations = """
            {"op":"replace","path":"emails[type eq \"home\"].type","value":"WORK"},
            {"op":"replace","path":"emails[value eq \"b\"].value","value":"A"},
            {"op":"remove","path":"emails"}
            """;

        // Act
        var error = Record.Exception(() => Apply(User, ScimIdentityResourceTypes.User, operations));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Fact]
    public void Apply_PlaintextWriteOnlyValueInTheStoredSnapshot_ThrowsWithoutEchoingTheValue()
    {
        // Arrange
        const string unsafeState = """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"password":"transient","userName":"max"}
            """;

        // Act
        var error = Record.Exception(() => Apply(
            unsafeState,
            ScimIdentityResourceTypes.User,
            """{"op":"replace","path":"active","value":false}"""));

        // Assert
        var failure = Assert.IsType<InvalidOperationException>(error);
        Assert.DoesNotContain("transient", failure.Message);
    }

    [Theory]
    [InlineData("""{"op":"replace","path":"nickName","value":[]}""")]
    [InlineData("""{"op":"replace","path":"name","value":[]}""")]
    [InlineData("""{"op":"replace","value":{"name":{"givenName":[]}}}""")]
    [InlineData("""{"op":"replace","path":"emails[type eq \"work\"].value","value":[]}""")]
    [InlineData("""{"op":"replace","path":"userName","value":[]}""")]
    [InlineData("""{"op":"replace","path":"password","value":[]}""")]
    public void Apply_EmptyArrayForASingleValuedAttribute_ThrowsInvalidValue(
        string operation
    )
    {
        // Act
        var error = Record.Exception(() => Apply(User, ScimIdentityResourceTypes.User, operation));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Fact]
    public void Apply_EmptyArrayForAWholeMultiValuedAttribute_RemovesTheAttribute()
    {
        // Arrange
        const string operation = """{"op":"replace","path":"emails","value":[]}""";

        // Act
        var result = Apply(User, ScimIdentityResourceTypes.User, operation);

        // Assert
        Assert.True(result.Changed);
        Assert.False(result.Resource.TryGetProperty("emails", out _));
    }

    private static ScimPatchResult Apply(
        string json,
        ScimResourceTypeDefinition type,
        string operations,
        ScimCompatibilityProfile profile = ScimCompatibilityProfile.Default
    )
    {
        using var current = JsonDocument.Parse(json);

        return ScimPatchApplicator.Apply(
            current.RootElement,
            type,
            Parse(type, operations, profile),
            new ScimFilterEvaluator());
    }

    private static ImmutableArray<ScimPatchOperation> Parse(
        ScimResourceTypeDefinition type,
        string operations,
        ScimCompatibilityProfile profile = ScimCompatibilityProfile.Default
    )
    {
        using var document = JsonDocument.Parse(
            $$"""{"schemas":["{{ScimMessageUris.PatchOp}}"],"Operations":[{{operations}}]}""");

        return ScimPatchParser.ParseElement(document.RootElement, type, profile);
    }

    private static JsonElement Element(
        string json
    )
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string Sorted(
        JsonElement value
    ) => JsonSerializer.Serialize(
        new SortedDictionary<string, JsonElement>(
            value
                .EnumerateObject()
                .ToDictionary(member => member.Name, member => member.Value),
            StringComparer.Ordinal));
}
