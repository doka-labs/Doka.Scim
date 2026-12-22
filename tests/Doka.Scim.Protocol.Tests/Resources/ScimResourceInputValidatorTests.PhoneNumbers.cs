using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    [Theory]
    [InlineData("+1 (201) 555-0123", "tel:+12015550123")]
    [InlineData("tel:+1-201-555-0123", "tel:+12015550123")]
    [InlineData("TEL:+1.201.555.0123", "tel:+12015550123")]
    [InlineData("+1 201 555 0123;ext=7", "tel:+12015550123;ext=7")]
    public void Parse_GlobalPhoneNumber_StoresTheCanonicalTelUriAsTheValue(
        string number,
        string canonical
    )
    {
        // Act
        var phone = ParsePhone(number, null, true);

        // Assert
        Assert.Equal(
            canonical,
            phone
                .GetProperty("value")
                .GetString());

        Assert.False(phone.TryGetProperty("display", out _));
    }

    [Theory]
    [InlineData("555-0123")]
    [InlineData("(201) 555-0123")]
    [InlineData("+1 201 555 0123; ext=7")]
    [InlineData("+1 201 555 0123 x7")]
    public void Parse_NumberWithoutAnUnambiguousGlobalForm_KeepsTheValueAsSent(
        string number
    )
    {
        // Act
        var phone = ParsePhone(number, null, true);

        // Assert
        Assert.Equal(
            number,
            phone
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public void Parse_GlobalPhoneNumberWithADisplay_KeepsTheDisplayAsSent()
    {
        // Act
        var phone = ParsePhone("+1 201 555 0123", "Office", true);

        // Assert
        Assert.Equal(
            "Office",
            phone
                .GetProperty("display")
                .GetString());
    }

    [Fact]
    public void Parse_GlobalPhoneNumberOnAConnectionThatKeepsValues_KeepsTheValueAsSent()
    {
        // Act
        var phone = ParsePhone("+1 201 555 0123", null, false);

        // Assert
        Assert.Equal(
            "+1 201 555 0123",
            phone
                .GetProperty("value")
                .GetString());

        Assert.False(phone.TryGetProperty("display", out _));
    }

    [Fact]
    public void Parse_TwoSpellingsOfOneGlobalNumberWithTheSameType_ThrowsInvalidValue()
    {
        // Arrange
        var body = """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada","phoneNumbers":[
             {"value":"+1 201 555 0123","type":"work"},{"value":"tel:+1-201-555-0123","type":"work"}]}
            """u8.ToArray();

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(
            body,
            ScimIdentityResourceTypes.User,
            64,
            null,
            true));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Fact]
    public void Parse_TwoSpellingsOfOneGlobalNumberOnAConnectionThatKeepsValues_KeepsBoth()
    {
        // Arrange
        var body = """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ada","phoneNumbers":[
             {"value":"+1 201 555 0123","type":"work"},{"value":"tel:+1-201-555-0123","type":"work"}]}
            """u8.ToArray();

        // Act
        var phones = ScimResourceInputValidator
            .Parse(body, ScimIdentityResourceTypes.User, 64, null, false)
            .WritableAttributes
            .GetProperty("phoneNumbers");

        // Assert
        Assert.Equal(2, phones.GetArrayLength());
    }

    private static JsonElement ParsePhone(
        string number,
        string? display,
        bool canonicalValues
    )
    {
        var element = display is null
            ? new Dictionary<string, string> { ["value"] = number }
            : new Dictionary<string, string>
            {
                ["value"] = number,
                ["display"] = display,
            };

        var body = JsonSerializer.SerializeToUtf8Bytes(
            new Dictionary<string, object>
            {
                ["schemas"] = new[] { ScimSchemaUris.User },
                ["userName"] = "ada",
                ["phoneNumbers"] = new[] { element },
            });

        return ScimResourceInputValidator
            .Parse(body, ScimIdentityResourceTypes.User, 64, null, canonicalValues)
            .WritableAttributes
            .GetProperty("phoneNumbers")[0];
    }
}
