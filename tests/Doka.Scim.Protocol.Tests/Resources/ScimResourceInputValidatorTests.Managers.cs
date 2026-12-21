using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    private static readonly string s_enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

    private static readonly string s_changeReference =
        $$"""{"op":"replace","path":"{{s_enterprise}}:manager.$ref","value":"Staff/D%2FE"}""";

    private static readonly string s_repairValue =
        $$"""{"op":"replace","path":"{{s_enterprise}}:manager.value","value":"D/E"}""";

    private static readonly ScimResourceTypeDefinition s_staff = new(
        "User",
        "/Staff",
        ScimIdentitySchemas.User,
        ScimIdentityResourceTypes.User.Extensions);

    private static readonly ScimFilterEvaluator s_staffEvaluator = new(
        serviceBase: new Uri("https://example.test/scim/v2/"),
        referenceTypes: [s_staff]);

    [Fact]
    public void ParseRedactedState_ManagerReferenceContradictingTheManagerValue_ThrowsInvalidValue()
    {
        // Arrange
        var inconsistent = ManagedPerson("Staff/B%2FC");

        // Act
        var failure = Record.Exception(()
            => ScimResourceInputValidator.ParseRedactedState(inconsistent, s_staff, _ => false, s_staffEvaluator));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal((400, "invalidValue"), (error.Status, error.ScimType));
    }

    [Fact]
    public void Apply_PatchLeavingTheManagerReferenceContradictingTheValue_ThrowsInvalidValue()
    {
        // Arrange
        var state = ManagedPerson("Staff/A");

        // Act
        var failure = Record.Exception(() => ApplyToStaff(state, s_changeReference));

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal((400, "invalidValue"), (rejected.Status, rejected.ScimType));
    }

    [Fact]
    public void ParseRedactedState_PatchRepairingTheManagerValueInALaterOperation_StoresTheRepairedValue()
    {
        // Arrange
        var state = ManagedPerson("Staff/A");
        var result = ApplyToStaff(state, s_changeReference + "," + s_repairValue);

        // Act
        var valid = ScimResourceInputValidator.ParseRedactedState(
            result.Resource,
            s_staff,
            _ => false,
            s_staffEvaluator);

        // Assert
        Assert.Equal(
            "D/E",
            valid
                .WritableAttributes
                .GetProperty(s_enterprise)
                .GetProperty("manager")
                .GetProperty("value")
                .GetString());
    }

    private static JsonElement ManagedPerson(
        string managerReference
    )
    {
        using var document = JsonDocument.Parse(
            $$"""
            {"schemas":["{{s_staff.BaseSchema.Id}}","{{s_enterprise}}"],"userName":"person",
             "{{s_enterprise}}":{"manager":{"value":"A","$ref":"{{managerReference}}"} } }
            """);

        return document.RootElement.Clone();
    }

    private static ScimPatchResult ApplyToStaff(
        JsonElement state,
        string operations
    ) => ScimPatchApplicator.Apply(
        state,
        s_staff,
        ScimPatchParser.Parse(
            Encoding.UTF8.GetBytes(
                """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[""" + operations + "]}"),
            s_staff),
        s_staffEvaluator);
}
