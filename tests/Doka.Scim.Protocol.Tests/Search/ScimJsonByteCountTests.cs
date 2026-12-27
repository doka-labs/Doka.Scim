using System.Text.Json;
using Doka.Scim.Protocol.Search;

namespace Doka.Scim.Protocol.Tests.Search;

public sealed class ScimJsonByteCountTests
{
    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"a":[1,1.50,-0.0,1E30,true,false,null,{}]}""")]
    [InlineData("""{ "spaced" : [ 1 , 2 ] }""")]
    [InlineData("""{"text":"\"\\\/\b\f\n\r\t\u0000<>&'+`"}""")]
    [InlineData("""{"text":"\u00e9\u65e5\ud83d\ude00\u2028\u007f\u0080"}""")]
    [InlineData("""{"n\u00e9<":"\u0041"}""")]
    public void Of_ParsedObject_IsTheSerializedLength(
        string json
    )
    {
        // Arrange
        var value = Assert.IsType<JsonObject>(JsonNode.Parse(json));

        // Act
        var count = ScimJsonByteCount.Of(value);

        // Assert
        Assert.Equal(
            JsonSerializer.SerializeToUtf8Bytes(value)
                .Length,
            count);
    }

    // WHY: These lengths cross the buffers of the serializer, and the text needs escapes of several bytes.
    [Theory]
    [InlineData(1)]
    [InlineData(4096)]
    [InlineData(200_000)]
    public void Of_LongText_IsTheSerializedLength(
        int length
    )
    {
        // Arrange
        var value = new JsonObject
        {
            ["plain"] = new string('x', length),
            ["escaped"] = new string('\u00e9', length),
        };

        // Act
        var count = ScimJsonByteCount.Of(value);

        // Assert
        Assert.Equal(
            JsonSerializer.SerializeToUtf8Bytes(value)
                .Length,
            count);
    }
}
