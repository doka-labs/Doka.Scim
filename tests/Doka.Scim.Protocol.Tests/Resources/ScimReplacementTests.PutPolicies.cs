using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimReplacementTests
{
    private const string ProfileSchema = "urn:example:Profile";
    private const string InvalidRule = "Expected an optional read-write field with an unambiguous owner.";
    private const string ConflictingRules = "Conflicting PUT omission rules.";
    private const string InvalidDefault = "Expected a default value that its attribute accepts from a client.";

    private static readonly ScimResourceTypeDefinition s_profile = new(
        "Profile",
        "/Profiles",
        new ScimSchemaDefinition(
            ProfileSchema,
            "Profile",
            [
                new ScimAttributeDefinition("name", ScimAttributeType.Text, required: true),
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition("note", ScimAttributeType.Text),
                new ScimAttributeDefinition("enabled", ScimAttributeType.Boolean),
                new ScimAttributeDefinition("level", ScimAttributeType.WholeNumber),
                new ScimAttributeDefinition("tags", ScimAttributeType.Text, multiValued: true),
                new ScimAttributeDefinition(
                    "contact",
                    ScimAttributeType.Complex,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("mail", ScimAttributeType.Text),
                        new ScimAttributeDefinition("phone", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "stamp",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly),
                    ]),
                new ScimAttributeDefinition(
                    "places",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes: [new ScimAttributeDefinition("city", ScimAttributeType.Text)]),
                new ScimAttributeDefinition("serial", ScimAttributeType.Text, mutability: ScimMutability.Immutable),
                new ScimAttributeDefinition("server", ScimAttributeType.Text, mutability: ScimMutability.ReadOnly),
                new ScimAttributeDefinition("secret", ScimAttributeType.Text, mutability: ScimMutability.WriteOnly),
            ]));

    private static readonly JsonElement s_storedProfile = Element(
        """
        {"name":"Alpha","label":"old","note":"kept only by a rule","enabled":true,"level":7,
         "tags":["a","b"],"contact":{"mail":"a@example.com","phone":"1"} }
        """);

    public static TheoryData<string, string, string> SuppliedValuesADefaultMustNotReplace => new()
    {
        { "enabled", "false", "true" },
        { "level", "0", "5" },
        { "label", "\"\"", "\"new\"" },
        { "tags", "[\"c\"]", "[\"d\"]" },
    };

    public static TheoryData<string, string> RulesOutsideTheAllowedFields => new()
    {
        { ProfileSchema, "name" },
        { ProfileSchema, "serial" },
        { ProfileSchema, "server" },
        { ProfileSchema, "secret" },
        { ProfileSchema, "schemas" },
        { ProfileSchema, "unknown" },
        { ProfileSchema, "contact.unknown" },
        { ProfileSchema, "contact.mail.domain" },
        { ProfileSchema, "places.city" },
        { "urn:example:Other", "label" },
    };

    public static TheoryData<string, string> RulePairsWithOneOwner => new()
    {
        { "label", "label" },
        { "contact", "contact.mail" },
        { "contact.mail", "contact" },
    };

    [Fact]
    public void Apply_OmissionUnderAPreservationRule_KeepsOnlyTheNamedAttribute()
    {
        // Arrange
        var policy = ProfilePolicy(new ScimPutRule(ProfileSchema, "label"));

        // Act
        var result = ScimReplacement.Apply(s_storedProfile, s_profile, ProfileRequest(""), policy: policy);

        // Assert
        Assert.Equal(
            ["label", "name", "schemas"],
            result
                .WritableAttributes
                .EnumerateObject()
                .Select(member => member.Name)
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            "old",
            result
                .WritableAttributes
                .GetProperty("label")
                .GetString());
    }

    [Fact]
    public void Apply_OmissionUnderAPreservationRuleWithoutAStoredValue_LeavesTheAttributeAbsent()
    {
        // Arrange
        var policy = ProfilePolicy(new ScimPutRule(ProfileSchema, "label"));
        var stored = Element("""{"name":"Alpha"}""");

        // Act
        var result = ScimReplacement.Apply(stored, s_profile, ProfileRequest(""), policy: policy);

        // Assert
        Assert.False(result.WritableAttributes.TryGetProperty("label", out _));
    }

    [Theory]
    [InlineData("label", "null", null)]
    [InlineData("label", "null", "\"new\"")]
    [InlineData("tags", "[]", null)]
    [InlineData("tags", "[]", "[\"d\"]")]
    [InlineData("tags", "null", "[\"d\"]")]
    [InlineData("contact", "null", null)]
    public void Apply_ExplicitClearingUnderARule_RemovesTheStoredValue(
        string attribute,
        string cleared,
        string? defaultValue
    )
    {
        // Arrange
        var policy = ProfilePolicy(new ScimPutRule(ProfileSchema, attribute, Default(defaultValue)));
        var request = ProfileRequest($""","{attribute}":{cleared}""");

        // Act
        var result = ScimReplacement.Apply(s_storedProfile, s_profile, request, policy: policy);

        // Assert
        Assert.True(IsEmpty(result.WritableAttributes, attribute));
    }

    [Theory]
    [MemberData(nameof(SuppliedValuesADefaultMustNotReplace))]
    public void Apply_SuppliedValueUnderADefault_KeepsTheSuppliedValue(
        string attribute,
        string supplied,
        string defaultValue
    )
    {
        // Arrange
        var policy = ProfilePolicy(new ScimPutRule(ProfileSchema, attribute, Element(defaultValue)));
        var request = ProfileRequest($""","{attribute}":{supplied}""");

        // Act
        var result = ScimReplacement.Apply(s_storedProfile, s_profile, request, policy: policy);

        // Assert
        Assert.Equal(
            supplied,
            result
                .WritableAttributes
                .GetProperty(attribute)
                .GetRawText());
    }

    [Theory]
    [InlineData(null, """["a","b"]""")]
    [InlineData("""["d"]""", """["d"]""")]
    public void Apply_OmittedCollectionUnderARule_StoresThePreservedOrDefaultValues(
        string? defaultValue,
        string expected
    )
    {
        // Arrange
        var policy = ProfilePolicy(new ScimPutRule(ProfileSchema, "tags", Default(defaultValue)));

        // Act
        var result = ScimReplacement.Apply(s_storedProfile, s_profile, ProfileRequest(""), policy: policy);

        // Assert
        Assert.Equal(
            expected,
            result
                .WritableAttributes
                .GetProperty("tags")
                .GetRawText());
    }

    [Theory]
    [InlineData("", """{"mail":"a@example.com"}""")]
    [InlineData(""","contact":{"phone":"2"}""", """{"phone":"2","mail":"a@example.com"}""")]
    [InlineData(""","contact":{"mail":null,"phone":"2"}""", """{"mail":null,"phone":"2"}""")]
    public void Apply_SubAttributeRule_KeepsOnlyTheNamedSubAttribute(
        string contact,
        string expected
    )
    {
        // Arrange
        var policy = ProfilePolicy(new ScimPutRule(ProfileSchema, "contact.mail"));

        // Act
        var result = ScimReplacement.Apply(s_storedProfile, s_profile, ProfileRequest(contact), policy: policy);

        // Assert
        Assert.Equal(Members(Element(expected)), Members(result.WritableAttributes.GetProperty("contact")));
    }

    [Fact]
    public void Apply_DefaultInAnExtensionTheRequestOmits_AddsTheExtensionAndItsSchema()
    {
        // Arrange
        var policy = new ScimPutPolicy(
            s_user,
            "directory-v2",
            [new ScimPutRule(s_enterprise, "department", JsonSerializer.SerializeToElement("Unassigned"))]);

        var stored = Element($$"""{"schemas":["{{s_user.BaseSchema.Id}}"],"userName":"person"}""");
        var request = ScimResourceInputValidator.Parse(
            Encoding.UTF8.GetBytes($$"""{"schemas":["{{s_user.BaseSchema.Id}}"],"userName":"person"}"""),
            s_user);

        // Act
        var result = ScimReplacement.Apply(stored, s_user, request, s_userEvaluator, policy: policy);

        // Assert
        Assert.Equal(
            "Unassigned",
            result
                .WritableAttributes
                .GetProperty(s_enterprise)
                .GetProperty("department")
                .GetString());

        Assert.Equal(
            [s_user.BaseSchema.Id, s_enterprise],
            result
                .WritableAttributes
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(schema => schema.GetString()));
    }

    [Fact]
    public void Apply_PolicyCompiledForAnotherResourceType_ChangesNothing()
    {
        // Arrange
        var policy = LabelDefault();

        // Act
        var result = ScimReplacement.Apply(s_storedProfile, s_profile, ProfileRequest(""), policy: policy);

        // Assert
        Assert.False(result.WritableAttributes.TryGetProperty("label", out _));
    }

    [Fact]
    public void Constructor_NamedOptionalFields_ExposesTheGeneration()
    {
        // Act
        var policy = new ScimPutPolicy(
            s_profile,
            "client-a-v4",
            [
                new ScimPutRule(ProfileSchema, "label"),
                new ScimPutRule(ProfileSchema, "contact.mail"),
                new ScimPutRule(ProfileSchema, "contact.phone", JsonSerializer.SerializeToElement("0")),
            ]);

        // Assert
        Assert.Equal("client-a-v4", policy.Generation);
    }

    [Theory]
    [MemberData(nameof(RulesOutsideTheAllowedFields))]
    public void Constructor_RuleOutsideTheOptionalReadWriteFields_ThrowsArgumentExceptionForTheRules(
        string schema,
        string attribute
    )
    {
        // Act
        var error = Record.Exception(() => ProfilePolicy(new ScimPutRule(schema, attribute)));

        // Assert
        var failure = Assert.IsType<ArgumentException>(error);
        Assert.Equal("rules", failure.ParamName);
        Assert.StartsWith(InvalidRule, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(RulePairsWithOneOwner))]
    public void Constructor_TwoRulesForOneOwner_ThrowsArgumentExceptionForTheRules(
        string first,
        string second
    )
    {
        // Act
        var error = Record.Exception(() => ProfilePolicy(
            new ScimPutRule(ProfileSchema, first),
            new ScimPutRule(ProfileSchema, second, JsonSerializer.SerializeToElement("x"))));

        // Assert
        var failure = Assert.IsType<ArgumentException>(error);
        Assert.Equal("rules", failure.ParamName);
        Assert.StartsWith(ConflictingRules, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("label", "5")]
    [InlineData("label", "null")]
    [InlineData("enabled", "\"yes\"")]
    [InlineData("level", "1.5")]
    [InlineData("tags", "\"a\"")]
    [InlineData("contact", """{"unknown":"x"}""")]
    [InlineData("contact", """{"mail":"a@example.com","stamp":"x"}""")]
    public void Constructor_DefaultItsAttributeRejects_ThrowsArgumentExceptionForTheRules(
        string attribute,
        string defaultValue
    )
    {
        // Act
        var error = Record.Exception(() => ProfilePolicy(
            new ScimPutRule(ProfileSchema, attribute, Element(defaultValue))));

        // Assert
        var failure = Assert.IsType<ArgumentException>(error);
        Assert.Equal("rules", failure.ParamName);
        Assert.StartsWith(InvalidDefault, failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_MissingGeneration_ThrowsArgumentExceptionForTheGeneration(
        string? generation
    )
    {
        // Act
        var error = Record.Exception(() => new ScimPutPolicy(s_profile, generation!, []));

        // Assert
        var failure = Assert.IsType<ArgumentException>(error, exactMatch: false);
        Assert.Equal("generation", failure.ParamName);
    }

    private static ScimPutPolicy ProfilePolicy(
        params ScimPutRule[] rules
    ) => new(s_profile, "client-a-v1", rules);

    private static ScimResourceInput ProfileRequest(
        string members
    ) => ScimResourceInputValidator.Parse(
        Encoding.UTF8.GetBytes($$"""{"schemas":["{{ProfileSchema}}"],"name":"Beta"{{members}}}"""),
        s_profile);

    private static JsonElement? Default(
        string? json
    ) => json is null
        ? null
        : Element(json);

    private static bool IsEmpty(
        JsonElement resource,
        string attribute
    ) => !resource.TryGetProperty(attribute, out var value)
        || value.ValueKind == JsonValueKind.Null
        || (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0);

    private static string[] Members(
        JsonElement value
    ) => value
        .EnumerateObject()
        .Select(member => member.Name + "=" + member.Value.GetRawText())
        .Order(StringComparer.Ordinal)

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
