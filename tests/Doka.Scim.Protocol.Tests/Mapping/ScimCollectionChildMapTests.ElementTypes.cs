using System.Collections.Generic;
using System.Text.Json;

namespace Doka.Scim.Protocol.Tests.Mapping;

public sealed partial class ScimCollectionChildMapTests
{
    private const string LabelAndNumbers = """[{"label":"source","numbers":[1,2]}]""";

    [Theory]
    [InlineData(Extension + ":contacts.secret")]
    [InlineData(Extension + ":contacts.concealed")]
    [InlineData(Extension + ":contacts")]
    [InlineData("groups.value")]
    [InlineData("name.familyName")]
    public void ConvertValues_AmbiguousProtectedOrNonCollectionSource_ThrowsArgumentException(
        string path
    )
    {
        // Act
        var error = Record.Exception(() => Map()
            .ConvertValues<string, string?>(path, row => row.Profile, string.Concat));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(Extension + ":contacts")]
    [InlineData(Labels)]
    public void Convert_ComplexListOrItsChildAsOneValue_ThrowsArgumentException(
        string path
    )
    {
        // Act
        var error = Record.Exception(() => Map()
            .Convert(path, row => row.Profile, value => value.GetRawText()));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("""[{"label":{"secret":"private"}}]""")]
    [InlineData("""[{"label":[{"secret":"private"}]}]""")]
    public void Compute_StructuredDataInAScalarChild_ThrowsInvalidValueBeforeTheConverterRuns(
        string body
    )
    {
        // Arrange
        var map = Map()
            .ConvertValues<JsonElement, string?>(
                Labels,
                row => row.Profile,
                _ => throw new InvalidOperationException("The converter must not receive malformed child content."))
            .Compile();

        // Act
        var error = Record.Exception(() => map.Compute("Profile", Document(body)));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", protocolError.ScimType);
    }

    [Fact]
    public void ConvertValues_NumberElementForATextChild_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => Map()
            .ConvertValues<int, string?>(Labels, row => row.Profile, _ => null));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void ConvertValues_ListElementForATextChild_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => Map()
            .ConvertValues<List<string>, string?>(Labels, row => row.Profile, _ => null));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void ConvertValues_ScalarElementForAMultiValuedChild_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => Map()
            .ConvertValues<int, string?>(Numbers, row => row.Profile, _ => null));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void ConvertValues_TextArrayElementForANumberChild_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => Map()
            .ConvertValues<string[], string?>(Numbers, row => row.Profile, _ => null));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void ConvertValues_ByteArrayElementForANumberChild_ThrowsArgumentException()
    {
        // Act
        var error = Record.Exception(() => Map()
            .ConvertValues<byte[], string?>(Numbers, row => row.Profile, _ => null));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Compute_JsonElementValues_PassesTheChildValueAsJson()
    {
        // Arrange
        var loose = Map()
            .ConvertValues<JsonElement, string?>(
                Labels,
                row => row.Profile,
                values => values[0]
                    .GetString())
            .Compile();

        // Act
        var computed = loose.Compute("Profile", Document(LabelAndNumbers));

        // Assert
        Assert.Equal("source", computed.GetString());
    }

    [Fact]
    public void Compute_ElementTypeWithItsOwnJsonConverter_ReadsTheChildValueThroughThatConverter()
    {
        // Arrange
        var typed = Map()
            .ConvertValues<Label, string?>(Labels, row => row.Profile, values => values[0].Text)
            .Compile();

        // Act
        var computed = typed.Compute("Profile", Document(LabelAndNumbers));

        // Assert
        Assert.Equal("source", computed.GetString());
    }

    [Fact]
    public void Compute_ReadOnlyListElementForAMultiValuedChild_PassesTheValuesOfEachItem()
    {
        // Arrange
        var arrays = Map()
            .ConvertValues<IReadOnlyList<int>, string?>(
                Numbers,
                row => row.Profile,
                groups => string.Join("|", groups[0]))
            .Compile();

        // Act
        var computed = arrays.Compute("Profile", Document(LabelAndNumbers));

        // Assert
        Assert.Equal("1|2", computed.GetString());
    }

    [Fact]
    public void Compute_ByteArrayElementForATextChild_DecodesTheBase64Text()
    {
        // Arrange
        var binary = Map()
            .ConvertValues<byte[], string?>(Labels, row => row.Profile, input => Convert.ToHexString(input[0]))
            .Compile();

        // Act
        var computed = binary.Compute("Profile", Document("""[{"label":"CQ==","numbers":[1,2]}]"""));

        // Assert
        Assert.Equal("09", computed.GetString());
    }

    [Fact]
    public void Compute_NullableNumberArrayElementForAMultiValuedChild_KeepsTheNumbers()
    {
        // Arrange
        var nullable = Map()
            .ConvertValues<int?[], string?>(Numbers, row => row.Profile, groups => string.Join("|", groups[0]))
            .Compile();

        // Act
        var computed = nullable.Compute("Profile", Document("""[{"label":"CQ==","numbers":[1,2]}]"""));

        // Assert
        Assert.Equal("1|2", computed.GetString());
    }
}
