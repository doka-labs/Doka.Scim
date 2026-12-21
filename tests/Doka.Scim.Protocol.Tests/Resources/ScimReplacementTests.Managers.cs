using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimReplacementTests
{
    private static readonly ScimResourceTypeDefinition s_user = ScimIdentityResourceTypes.User;

    private static readonly string s_enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

    private static readonly ScimFilterEvaluator s_userEvaluator = new(
        serviceBase: new Uri("https://example.test/scim/v2/"),
        referenceTypes: [s_user]);

    private static readonly ScimPutPolicy s_keepManagerId = new(
        s_user,
        "directory",
        [new ScimPutRule(s_enterprise, "manager.value")]);

    [Fact]
    public void Apply_PolicyPreservedManagerIdContradictingTheNewLocalReference_ThrowsInvalidValue()
    {
        // Arrange
        var current = ManagedPerson();
        var conflict = ManagerRequest("Users/C");

        // Act
        var error = Record.Exception(() => ScimReplacement.Apply(
            current,
            s_user,
            conflict,
            s_userEvaluator,
            policy: s_keepManagerId));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (failure.Status, failure.ScimType));
    }

    [Fact]
    public void Apply_NewLocalManagerReferenceWithoutAPolicy_DropsTheFormerManagerId()
    {
        // Arrange
        var current = ManagedPerson();
        var conflict = ManagerRequest("Users/C");

        // Act
        var single = ScimReplacement.Apply(current, s_user, conflict, s_userEvaluator);

        // Assert
        Assert.False(
            single
                .WritableAttributes
                .GetProperty(s_enterprise)
                .GetProperty("manager")
                .TryGetProperty("value", out _));
    }

    [Fact]
    public void Apply_PolicyPreservedManagerIdMatchingTheNewLocalReference_KeepsTheManagerId()
    {
        // Arrange
        var current = ManagedPerson();
        var request = ManagerRequest("Users/A%2FB");

        // Act
        var consistent = ScimReplacement.Apply(current, s_user, request, s_userEvaluator, policy: s_keepManagerId);

        // Assert
        Assert.Equal(
            "A/B",
            consistent
                .WritableAttributes
                .GetProperty(s_enterprise)
                .GetProperty("manager")
                .GetProperty("value")
                .GetString());
    }

    private static JsonElement ManagedPerson() => Element(
        $$"""
        {"schemas":["{{s_user.BaseSchema.Id}}","{{s_enterprise}}"],"userName":"person",
         "{{s_enterprise}}":{"manager":{"value":"A/B","$ref":"Users/A%2FB"} } }
        """);

    private static ScimResourceInput ManagerRequest(
        string reference
    ) => ScimResourceInputValidator.Parse(
        Encoding.UTF8.GetBytes(
            $$"""
            {"schemas":["{{s_user.BaseSchema.Id}}","{{s_enterprise}}"],"userName":"person",
             "{{s_enterprise}}":{"manager":{"$ref":"{{reference}}"} } }
            """),
        s_user);
}
