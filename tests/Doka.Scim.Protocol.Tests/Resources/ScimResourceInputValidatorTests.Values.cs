using System.Text.Json;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    [Theory]
    [InlineData("points", "-0")]
    [InlineData("cost", "-0.00")]
    [InlineData("cost", "1.50E+20")]
    [InlineData("active", "false")]
    public void Parse_ScalarInTheDeclaredWireType_StoresTheLiteralAsReceived(
        string field,
        string literal
    )
    {
        // Arrange
        var body = $$"""{"schemas":["urn:example:Entry"],"name":"sample","{{field}}":{{literal}}}""";

        // Act
        var input = Parse(body);

        // Assert
        Assert.Equal(
            literal,
            input
                .WritableAttributes
                .GetProperty(field)
                .GetRawText());
    }

    [Theory]
    [InlineData("points", "1.0")]
    [InlineData("points", "10E-1")]
    [InlineData("cost", "0")]
    [InlineData("cost", "1e2")]
    [InlineData("active", "0")]
    public void Parse_ScalarOutsideTheDeclaredWireType_ThrowsInvalidValue(
        string field,
        string literal
    )
    {
        // Arrange
        var body = $$"""{"schemas":["urn:example:Entry"],"name":"sample","{{field}}":{{literal}}}""";

        // Act
        var failure = Record.Exception(() => Parse(body));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("invalidValue", error.ScimType);
    }

    [Theory]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","NAME":"a"}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","\u006eame":"a"}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","other":{"x":1,"\u0078":1}}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","meta":{"version":"1","\u0076ersion":"2"}}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","addresses":[{"line":"A","Line":"B"}]}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","unknown":1,"Unknown":1}""")]
    public void Parse_RepeatedMemberName_ThrowsBadRequestWithoutAScimType(
        string body
    )
    {
        // Act
        var failure = Record.Exception(() => Parse(body));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Null(error.ScimType);
    }

    [Theory]
    [InlineData("""{"schemas":["urn:example:Entry"]}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":null}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","addresses":[{}]}""")]
    [InlineData(
        """{"schemas":["urn:example:Entry"],"name":"a","addresses":[{"line":"a","primary":true},"""
        + """{"line":"b","primary":true}]}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","points":1e2}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","cost":"2.00"}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","validFrom":"2025-02-29T00:00:00Z"}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","validFrom":"2024-01-01"}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","payload":"e==="}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","active":"false"}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","externalId":""}""")]
    [InlineData("""{"schemas":["urn:example:Entry","urn:unknown"],"name":"a"}""")]
    [InlineData("""{"name":"a"}""")]
    [InlineData("""{"schemas":null,"name":"a"}""")]
    [InlineData("""{"schemas":[],"name":"a"}""")]
    [InlineData("""{"schemas":"urn:example:Entry","name":"a"}""")]
    [InlineData("""{"schemas":["urn:example:Entry",1],"name":"a"}""")]
    [InlineData("""{"schemas":["urn:example:Entry","urn:example:Entry"],"name":"a"}""")]
    [InlineData("""{"schemas":["urn:example:X"],"name":"a","urn:example:X":{"name":"x"}}""")]
    [InlineData("""{"schemas":["urn:example:Entry"],"name":"a","urn:example:X":{"name":"x"}}""")]
    [InlineData("""{"schemas":["urn:example:X","urn:example:Entry"],"name":"a","urn:example:X":{}}""")]
    [InlineData(
        """{"schemas":["urn:example:Entry","urn:example:X","urn:example:X"],"name":"a","urn:example:X":"""
        + """{"name":"x"}}""")]
    [InlineData("""{"schemas":["urn:example:Entry","urn:example:x"],"name":"a","urn:example:X":{"name":"x"}}""")]
    public void Parse_ViolationOfADeclaredTypeOrNamespace_ThrowsInvalidValue(
        string body
    )
    {
        // Act
        var error = Record.Exception(() => Parse(body));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [InlineData("12345-12-31T23:59:59.999999999999-14:00")]
    [InlineData("0000-02-29T00:00:00")]
    public void Parse_DateTimeWithinTheXmlDateTimeRange_StoresTheTextAsReceived(
        string text
    )
    {
        // Arrange
        var body = EntryValidFrom(text);

        // Act
        var input = Parse(body);

        // Assert
        Assert.Equal(
            text,
            input
                .WritableAttributes
                .GetProperty("validFrom")
                .GetString());
    }

    [Theory]
    [InlineData("1900-02-29T00:00:00Z")]
    [InlineData("2024-12-31T24:00:00.1Z")]
    [InlineData("2024-12-31T22:00:00+14:01")]
    public void Parse_DateTimeOutsideTheXmlDateTimeRange_ThrowsInvalidValue(
        string text
    )
    {
        // Arrange
        var body = EntryValidFrom(text);

        // Act
        var error = Record.Exception(() => Parse(body));

        // Assert
        Assert.Equal(
            "invalidValue",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    private static string EntryValidFrom(
        string text
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = s_schemaIds,
            name = "a",
            validFrom = text,
        });
}
