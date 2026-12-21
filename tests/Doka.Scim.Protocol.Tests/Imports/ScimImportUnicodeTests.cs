using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Importing;

namespace Doka.Scim.Protocol.Tests.Importing;

public sealed class ScimImportUnicodeTests
{
    [Theory]
    [InlineData(@"\uD800\uDC00\uDbFf\udFfF")]
    [InlineData(@"\\uD800")]
    [InlineData(@"\\\uD800\uDC00")]
    [InlineData(@"\uD7FF\n\uE000")]
    public void ReadJsonArray_WellFormedEscapesInAnIgnoredValue_ReturnsTheObject(
        string escaped
    )
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes("{\"unused\":\"" + escaped + "\"}");

        // Act
        var row = Assert.Single(ScimSourceRow.ReadJsonArray(Wrap(body)))
            .Fields;

        // Assert
        Assert.Equal(JsonValueKind.Object, row.ValueKind);
    }

    [Theory]
    [InlineData(@"\uD800")]
    [InlineData(@"\udc00")]
    [InlineData(@"\uD800\\uDC00")]
    [InlineData(@"\uD800x\uDC00")]
    [InlineData(@"\uD800\uDBFF")]
    public void ReadJsonArray_UnpairedSurrogateEscapeInAnIgnoredValue_ThrowsInvalidSyntax(
        string escaped
    )
    {
        // Arrange
        var body = Encoding.UTF8.GetBytes("{\"unused\":\"" + escaped + "\"}");

        // Act
        var error = Record.Exception(() => ScimSourceRow.ReadJsonArray(Wrap(body)));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidSyntax", rejection.ScimType);
    }

    [Fact]
    public void ReadJsonArray_InvalidUtf8AfterAnEscapeInAnIgnoredValue_ThrowsInvalidSyntax()
    {
        // Arrange
        var body = """{"unused":"\u0061!"}"""u8.ToArray();
        body[Array.IndexOf(body, (byte)'!')] = 0xff;

        // Act
        var error = Record.Exception(() => ScimSourceRow.ReadJsonArray(Wrap(body)));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidSyntax", rejection.ScimType);
    }

    [Fact]
    public void ReadKey_LongIgnoredEscapedValue_ReturnsTheKey()
    {
        // Arrange
        var path = ImmutableArray.Create("id");
        using var document = LongIgnoredEscapedValue();

        // Act
        var id = ScimImportPath.ReadKey(document.RootElement, path);

        // Assert
        Assert.Equal("17", id);
    }

    [Fact]
    public void ReadKey_LongIgnoredEscapedValueReadAgain_DoesNotAllocateInProportionToItsLength()
    {
        // Arrange
        var path = ImmutableArray.Create("id");
        using var document = LongIgnoredEscapedValue();
        var root = document.RootElement;

        // WHY: The first read pays one-time costs that the measured read must not include.
        _ = ScimImportPath.ReadKey(root, path);
        var start = GC.GetAllocatedBytesForCurrentThread();

        // Act
        var id = ScimImportPath.ReadKey(root, path);

        // Assert
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal("17", id);
        Assert.InRange(allocated, 0, 16 * 1024);
    }

    private static JsonDocument LongIgnoredEscapedValue() => JsonDocument.Parse(
        "{\"id\":\"17\",\"unused\":\"" + new string('a', 256 * 1024) + @"\uD83D\uDE03" + "\"}");

    private static byte[] Wrap(
        byte[] record
    )
    {
        var array = new byte[record.Length + 2];
        array[0] = (byte)'[';
        record.CopyTo(array, 1);
        array[^1] = (byte)']';

        return array;
    }
}
