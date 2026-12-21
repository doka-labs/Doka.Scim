using System.Text;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed partial class ScimResourceInputValidatorTests
{
    private static readonly string s_scalars = $"e{(char)0x0301}\U0001F30D";

    [Theory]
    [InlineData(new byte[] { 0xC0, 0xAF })]
    [InlineData(new byte[] { 0xF0, 0x9F })]
    [InlineData(new byte[] { 0xED, 0xA0, 0x80 })]
    public void Parse_ReadOnlyValueWithMalformedUtf8_ThrowsInvalidSyntax(
        byte[] invalid
    )
    {
        // Arrange
        var body = EntryWithId(invalid);

        // Act
        var failure = Record.Exception(() => ScimResourceInputValidator.Parse(body, s_type));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal("invalidSyntax", error.ScimType);
    }

    [Theory]
    [InlineData("\\uD800")]
    [InlineData("\\uDC00")]
    public void Parse_ReadOnlyValueWithALoneEscapedSurrogate_ThrowsInvalidSyntax(
        string invalid
    )
    {
        // Arrange
        var body = EntryWithId(Encoding.UTF8.GetBytes(invalid));

        // Act
        var failure = Record.Exception(() => ScimResourceInputValidator.Parse(body, s_type));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal("invalidSyntax", error.ScimType);
    }

    [Theory]
    [InlineData("\U0001F600")]
    [InlineData("\\uD83D\\uDE00")]
    public void Parse_ReadOnlyValueWithAWellFormedScalar_IgnoresTheValue(
        string valid
    )
    {
        // Arrange
        var body = EntryWithId(Encoding.UTF8.GetBytes(valid));

        // Act
        var input = ScimResourceInputValidator.Parse(body, s_type);

        // Assert
        Assert.False(input.WritableAttributes.TryGetProperty("id", out _));
    }

    [Fact]
    public void Parse_NameInLiteralUtf8_PreservesTheScalarSequence()
    {
        // Arrange
        var body = "{\"schemas\":[\"urn:example:Entry\"],\"name\":\"" + s_scalars + "\"}";

        // Act
        var literal = Parse(body);

        // Assert
        Assert.Equal(
            s_scalars,
            literal
                .WritableAttributes
                .GetProperty("name")
                .GetString());
    }

    [Fact]
    public void Parse_NameInEscapedJson_PreservesTheSameScalarSequence()
    {
        // Arrange
        const string body = """{"schemas":["urn:example:Entry"],"name":"e\u0301\ud83c\udf0d"}""";

        // Act
        var escaped = Parse(body);

        // Assert
        Assert.Equal(
            s_scalars,
            escaped
                .WritableAttributes
                .GetProperty("name")
                .GetString());
    }

    [Fact]
    public void Parse_UnknownMemberWithMalformedUtf8_ThrowsInvalidSyntax()
    {
        // Arrange
        byte[] malformed =
            [.. "{\"schemas\":[\"urn:example:Entry\"],\"name\":\"entry\",\"unknown\":\""u8, 0xC0, 0x80, .. "\"}"u8];

        // Act
        var failure = Record.Exception(() => ScimResourceInputValidator.Parse(malformed, s_type));

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("invalidSyntax", error.ScimType);
    }

    private static byte[] EntryWithId(
        byte[] id
    ) => [.. """{"schemas":["urn:example:Entry"],"name":"A","id":" """u8, .. id, .. "\"}"u8];
}
