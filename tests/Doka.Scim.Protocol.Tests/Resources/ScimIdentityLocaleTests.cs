using System.Collections.Generic;
using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed class ScimIdentityLocaleTests
{
    [Theory]
    [InlineData("locale", "en-u-ca-gregory")]
    [InlineData("locale", "en-t-ja")]
    [InlineData("locale", "en-a-test")]
    [InlineData("locale", "i-klingon")]
    [InlineData("locale", "en-GB-oed")]
    [InlineData("locale", "zh-cmn-Hans-CN")]
    [InlineData("locale", "zh-cmn-yue")]
    [InlineData("locale", "en-yue")]
    [InlineData("locale", "sl-rozaj-biske-1994")]
    [InlineData("locale", "x-pig-latin")]
    [InlineData("locale", "en-x-A-a")]
    [InlineData("locale", "es_419")]
    [InlineData("locale", "qaa-Qabx-XZ")]
    [InlineData("locale", "en-XYZZ")]
    [InlineData("preferredLanguage", "zh-hant, de-CH;Q=0.125, *;q=1.000")]
    [InlineData("preferredLanguage", " en,, *; q=0., ")]
    [InlineData("preferredLanguage", "x-unknown")]
    [InlineData("timezone", "UTC")]
    [InlineData("timezone", "America/Los_Angeles")]
    [InlineData("timezone", "US/Eastern")]
    [InlineData("timezone", "Etc/GMT+5")]
    public void Parse_CoreAttributeMeetsItsOwnStandard_StoresTheValueAsReceived(
        string field,
        string input
    )
    {
        // Arrange
        var body = UserWith(field, input);

        // Act
        var result = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(
            input,
            result
                .WritableAttributes
                .GetProperty(field)
                .GetString());
    }

    [Theory]
    [InlineData("locale", "de-1901-1901")]
    [InlineData("locale", "en-u-ca-gregory-u-nu-latn")]
    [InlineData("locale", "x")]
    [InlineData("locale", "en--US")]
    [InlineData("locale", "javascript")]
    [InlineData("preferredLanguage", "en;q=0.1234")]
    [InlineData("preferredLanguage", "en;q=1.01")]
    [InlineData("preferredLanguage", "en;q=.5")]
    [InlineData("preferredLanguage", "en_US")]
    [InlineData("preferredLanguage", "en-*")]
    [InlineData("preferredLanguage", "en-\u00c4")]
    [InlineData("preferredLanguage", "en\r\n,de")]
    [InlineData("timezone", "Pacific Standard Time")]
    [InlineData("timezone", "../etc/passwd")]
    public void Parse_CoreAttributeViolatesItsOwnStandard_RejectsWithInvalidValue(
        string field,
        string input
    )
    {
        // Arrange
        var body = UserWith(field, input);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Theory]
    [InlineData("US", "US")]
    [InlineData("se", "SE")]
    [InlineData("XZ", "XZ")]
    public void Parse_CountryOfTwoAsciiLetters_StoresTheUppercaseCode(
        string text,
        string expected
    )
    {
        // Arrange
        var body = UserWithCountry(text);

        // Act
        var result = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(
            expected,
            result
                .WritableAttributes
                .GetProperty("addresses")[0]
                .GetProperty("country")
                .GetString());
    }

    [Theory]
    [InlineData("USA")]
    [InlineData("4A")]
    [InlineData(" DE")]
    [InlineData("\u00c4T")]
    public void Parse_CountryNotOfTwoAsciiLetters_RejectsWithInvalidValue(
        string text
    )
    {
        // Arrange
        var body = UserWithCountry(text);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Fact]
    public void Parse_CustomSchemaReusingTheCoreAttributeNames_StoresItsValuesUnchecked()
    {
        // Arrange
        var schema = new ScimSchemaDefinition(
            "urn:example:custom:profile",
            "Profile",
            [
                new ScimAttributeDefinition("country", ScimAttributeType.Text),
                new ScimAttributeDefinition("timezone", ScimAttributeType.Text),
                new ScimAttributeDefinition("locale", ScimAttributeType.Text),
                new ScimAttributeDefinition("preferredLanguage", ScimAttributeType.Text),
            ]);

        var type = new ScimResourceTypeDefinition(
            "User",
            "/Users",
            ScimIdentitySchemas.User,
            [new ScimSchemaExtension(schema, false)]);

        var data = new Dictionary<string, object>
        {
            ["schemas"] = new[] { type.BaseSchema.Id, schema.Id },
            ["userName"] = "case",
            [schema.Id] = new
            {
                country = "full name",
                timezone = "host zone",
                locale = "some place",
                preferredLanguage = "human-readable",
            },
        };

        var body = JsonSerializer.SerializeToUtf8Bytes(data);

        // Act
        var result = ScimResourceInputValidator.Parse(body, type);

        // Assert
        Assert.Equal(
            "full name",
            result
                .WritableAttributes
                .GetProperty(schema.Id)
                .GetProperty("country")
                .GetString());
    }

    private static byte[] UserWith(
        string field,
        object value
    ) => JsonSerializer.SerializeToUtf8Bytes(
        new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id },
            ["userName"] = "case",
            [field] = value,
        });

    private static byte[] UserWithCountry(
        string country
    ) => UserWith("addresses", new[] { new { country } });
}
