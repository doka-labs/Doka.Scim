using System.Collections.Generic;
using System.Text.Json;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed class ScimIdentityLocaleWellFormednessTests
{
    private const string RandomIdentifier = "0f6c8c5e-6f39-4d0e-9a7b-6c1f1e7a2d11";

    [Theory]
    [InlineData("en-a-test")]
    [InlineData("zh-cmn-yue")]
    [InlineData("en-yue")]
    [InlineData("en-abc-def-ghi")]
    [InlineData("en-XYZZ")]
    [InlineData("xx-Xxxx-XX")]
    [InlineData("xx_YY")]
    [InlineData("de-999")]
    [InlineData("abcde")]
    [InlineData("en-abcde")]
    [InlineData("en-1abc")]
    [InlineData("en-Latn-US-x-private")]
    public void Parse_LocaleWellFormedButUnregistered_StoresTheValueAsReceived(
        string locale
    )
    {
        // Arrange
        var body = UserWith("locale", locale);

        // Act
        var result = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(locale, Stored(result, "locale"));
    }

    [Theory]
    [InlineData(RandomIdentifier)]
    [InlineData("e")]
    [InlineData("abcdefghi")]
    [InlineData("x")]
    [InlineData("-en")]
    [InlineData("en-")]
    [InlineData("en--US")]
    [InlineData("en US")]
    [InlineData("en-\u00fc")]
    [InlineData("en-abc-def-ghi-jkl")]
    [InlineData("en-ab1")]
    [InlineData("en-1ab")]
    [InlineData("en-Lat1")]
    [InlineData("en-U1")]
    [InlineData("en-abcdefghi")]
    [InlineData("en-a")]
    [InlineData("en-a-b")]
    [InlineData("en-x")]
    [InlineData("en-US-Latn")]
    public void Parse_LocaleViolatesLanguageTagSyntax_RejectsWithInvalidValue(
        string locale
    )
    {
        // Arrange
        var body = UserWith("locale", locale);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Theory]
    [InlineData("de-1901-1901")]
    [InlineData("en-u-ca-gregory-u-nu-latn")]
    [InlineData("en-a-one-a-two")]
    public void Parse_LocaleRepeatsVariantOrSingleton_RejectsWithInvalidValue(
        string locale
    )
    {
        // Arrange
        var body = UserWith("locale", locale);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Theory]
    [InlineData("Europe/New_City")]
    [InlineData("America/Indiana/New_Town")]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("Europe/St.-Somewhere")]
    [InlineData("Europe/Fourteen_Chars")]
    [InlineData("Newzone")]
    [InlineData("europe/new_city")]
    public void Parse_TimeZoneWellFormedButUnregistered_StoresTheValueAsReceived(
        string zone
    )
    {
        // Arrange
        var body = UserWith("timezone", zone);

        // Act
        var result = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(zone, Stored(result, "timezone"));
    }

    [Theory]
    [InlineData("america/los_angeles", "America/Los_Angeles")]
    [InlineData("EUROPE/BERLIN", "Europe/Berlin")]
    [InlineData("etc/gmt+5", "Etc/GMT+5")]
    [InlineData("utc", "UTC")]
    public void Parse_TimeZoneRegisteredInOtherCasing_StoresTheRegisteredSpelling(
        string zone,
        string registered
    )
    {
        // Arrange
        var body = UserWith("timezone", zone);

        // Act
        var result = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal(registered, Stored(result, "timezone"));
    }

    [Theory]
    [InlineData(RandomIdentifier)]
    [InlineData("Pacific Standard Time")]
    [InlineData("../etc/passwd")]
    [InlineData("Europe/..")]
    [InlineData("Europe/.")]
    [InlineData("/Europe/Berlin_New")]
    [InlineData("Europe/Berlin_New/")]
    [InlineData("Europe//Berlin_New")]
    [InlineData("Europe/-Berlin")]
    [InlineData("Europe/Fifteen_Letters")]
    [InlineData("Europe/Berlin2")]
    [InlineData("Etc/GMT+15")]
    [InlineData("CET-1CEST")]
    [InlineData("Europe/Z\u00fcrich")]
    [InlineData("Europe/New:City")]
    [InlineData("Etc/Unknown")]
    [InlineData("etc/unknown")]
    public void Parse_TimeZoneViolatesTimeZoneNameSyntax_RejectsWithInvalidValue(
        string zone
    )
    {
        // Arrange
        var body = UserWith("timezone", zone);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    [Fact]
    public void Parse_PreferredLanguageWithUnregisteredRange_StoresTheValueAsReceived()
    {
        // Arrange
        var body = UserWith("preferredLanguage", "zz-ZZ, xx;q=0.5");

        // Act
        var result = ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User);

        // Assert
        Assert.Equal("zz-ZZ, xx;q=0.5", Stored(result, "preferredLanguage"));
    }

    [Fact]
    public void Parse_PreferredLanguageIsRandomIdentifier_RejectsWithInvalidValue()
    {
        // Arrange
        var body = UserWith("preferredLanguage", RandomIdentifier);

        // Act
        var error = Record.Exception(() => ScimResourceInputValidator.Parse(body, ScimIdentityResourceTypes.User));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, rejection.Status);
        Assert.Equal("invalidValue", rejection.ScimType);
    }

    private static byte[] UserWith(
        string field,
        string value
    ) => JsonSerializer.SerializeToUtf8Bytes(
        new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id },
            ["userName"] = "case",
            [field] = value,
        });

    private static string? Stored(
        ScimResourceInput input,
        string field
    ) => input
        .WritableAttributes
        .GetProperty(field)
        .GetString();
}
