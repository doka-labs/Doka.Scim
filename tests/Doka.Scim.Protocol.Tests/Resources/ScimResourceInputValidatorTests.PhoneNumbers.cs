using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    [Theory]
    [InlineData("+1 (201) 555-0123")]
    [InlineData("tel:+1-201-555-0123")]
    [InlineData("TEL:+1.201.555.0123")]
    public void Parse_GlobalPhoneNumberWithoutDisplay_AddsTheCanonicalTelUriAsDisplayAndKeepsTheValue(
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

        Assert.Equal(
            "tel:+12015550123",
            phone
                .GetProperty("display")
                .GetString());
    }

    [Theory]
    [InlineData("555-0123", null)]
    [InlineData("+1 201 555 0123;ext=7", null)]
    [InlineData("+1 201 555 0123", "Office")]
    public void Parse_LocalNumberOrSentDisplay_AddsNoCanonicalDisplay(
        string number,
        string? display
    )
    {
        // Act
        var phone = ParsePhone(number, display, true);

        // Assert
        Assert.Equal(
            display,
            phone.TryGetProperty("display", out var sent)
                ? sent.GetString()
                : null);
    }

    [Fact]
    public void Parse_GlobalPhoneNumberOnAConnectionThatKeepsValues_AddsNoDisplay()
    {
        // Act
        var phone = ParsePhone("+1 201 555 0123", null, false);

        // Assert
        Assert.False(phone.TryGetProperty("display", out _));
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
