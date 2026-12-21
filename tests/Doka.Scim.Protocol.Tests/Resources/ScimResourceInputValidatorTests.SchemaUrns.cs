using System.Text;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Resources;
using Doka.Scim.Protocol.Search;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    [Theory]
    [InlineData("URN:ietf:params:scim:schemas:core:2.0:User")]
    [InlineData("urn:IETF:params:scim:schemas:core:2.0:User")]
    [InlineData("Urn:Ietf:params:scim:schemas:core:2.0:User")]
    public void Parse_SchemaUrnWithADifferentCaseInPrefixOrNamespace_BindsTheCanonicalSchema(
        string schema
    )
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes($$"""{"schemas":["{{schema}}"],"userName":"alice"}""");

        // Act
        var input = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(
            [ScimSchemaUris.User],
            input
                .WritableAttributes
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(item => item.GetString())
                .ToArray());
    }

    [Fact]
    public void Parse_ExtensionUrnWithADifferentCaseInTheNamespace_BindsTheCanonicalExtension()
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes(
            """{"userName":"alice","schemas":["urn:ietf:params:scim:schemas:core:2.0:User","""
            + """ "URN:IETF:params:scim:schemas:extension:enterprise:2.0:User"]}""");

        // Act
        var input = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(
            [ScimSchemaUris.User, ScimSchemaUris.EnterpriseUser],
            input
                .WritableAttributes
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(item => item.GetString())
                .ToArray());
    }

    [Theory]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:user")]
    [InlineData("urn:ietf:PARAMS:scim:schemas:core:2.0:User")]
    public void Parse_SchemaUrnWithADifferentCaseInTheNamespaceSpecificString_IsRejected(
        string schema
    )
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes($$"""{"schemas":["{{schema}}"],"userName":"alice"}""");

        // Act
        var failure = Record.Exception(() => ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Fact]
    public void Parse_ExtensionObjectKeyedByAnEquivalentUrn_BindsItsAttributesUnderTheCanonicalUrn()
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes(
            """{"userName":"alice","schemas":["urn:ietf:params:scim:schemas:core:2.0:User","""
            + """ "URN:IETF:params:scim:schemas:extension:enterprise:2.0:User"],"""
            + """ "URN:IETF:params:scim:schemas:extension:enterprise:2.0:User":{"employeeNumber":"7"}}""");

        // Act
        var input = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(
            "7",
            input
                .WritableAttributes
                .GetProperty(ScimSchemaUris.EnterpriseUser)
                .GetProperty("employeeNumber")
                .GetString());
    }

    [Fact]
    public void Parse_PatchOpUrnWithADifferentCaseInPrefixAndNamespace_IsAccepted()
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes(
            """{"schemas":["URN:IETF:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"displayName","value":"x"}]}""");

        // Act
        var operations = ScimPatchParser.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Single(operations);
    }

    [Fact]
    public void Parse_PatchOpUrnWithADifferentCaseInTheNamespaceSpecificString_IsRejected()
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:patchop"],"Operations":["""
            + """{"op":"replace","path":"displayName","value":"x"}]}""");

        // Act
        var failure = Record.Exception(() => ScimPatchParser.Parse(body, ScimIdentityResourceTypes.User));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Fact]
    public void ParseBody_SearchRequestUrnWithADifferentCaseInPrefixAndNamespace_IsAccepted()
    {
        // Arrange
        var body = """{"schemas":["URN:IETF:params:scim:api:messages:2.0:SearchRequest"]}"""u8.ToArray();

        // Act
        var failure = Record.Exception(() => ScimSearchRequest.ParseBody([], body, 64));

        // Assert
        Assert.Null(failure);
    }

    [Fact]
    public void ParseBody_SearchRequestUrnWithADifferentCaseInTheNamespaceSpecificString_IsRejected()
    {
        // Arrange
        var body = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:searchrequest"]}"""u8.ToArray();

        // Act
        var failure = Record.Exception(() => ScimSearchRequest.ParseBody([], body, 64));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }
}
