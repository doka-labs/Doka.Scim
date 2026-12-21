using System.Text.Json;
using Doka.Scim.Protocol.Importing;

namespace Doka.Scim.Protocol.Tests.Importing;

public sealed partial class ScimImportMapTests
{
    [Fact]
    public void ReadKey_PathThroughAnArrayRoot_ReturnsTheKeyTextUnchanged()
    {
        // Arrange
        using var rows = JsonDocument.Parse("""[{"id":"0007"}]""");

        // Act
        var key = ScimImportPath.ReadKey(rows.RootElement, ["0", "id"]);

        // Assert
        Assert.Equal("0007", key);
    }

    [Fact]
    public void ReadKey_EmptyPathOnAScalar_ReturnsTheScalarText()
    {
        // Arrange
        using var rows = JsonDocument.Parse("""[{"id":"0007"}]""");
        var scalar = rows
            .RootElement[0]
            .GetProperty("id");

        // Act
        var key = ScimImportPath.ReadKey(scalar, []);

        // Assert
        Assert.Equal("0007", key);
    }

    [Fact]
    public void ReadKey_UndefinedElement_ReturnsNull()
    {
        // Act
        var key = ScimImportPath.ReadKey(default, ["missing"]);

        // Assert
        Assert.Null(key);
    }

    [Fact]
    public void ReadKey_CanonicalIndexIntoAnArray_ReturnsTheItemValue()
    {
        // Arrange
        var record = Row(AccountsAndLabels);

        // Act
        var key = ScimImportPath.ReadKey(record, ["accounts", "0", "login"]);

        // Assert
        Assert.Equal("anna", key);
    }

    [Fact]
    public void ReadKey_IndexWithALeadingZeroIntoAnArray_ReturnsNull()
    {
        // Arrange
        var record = Row(AccountsAndLabels);

        // Act
        var key = ScimImportPath.ReadKey(record, ["accounts", "00", "login"]);

        // Assert
        Assert.Null(key);
    }

    [Theory]
    [InlineData("1\0")]
    [InlineData("1\0\0")]
    [InlineData("01")]
    [InlineData("2147483648")]
    public void ReadKey_InvalidArrayIndexIntoAnArray_ReturnsNull(
        string segment
    )
    {
        // Arrange
        var record = RowsAndLabel(segment);

        // Act
        var key = ScimImportPath.ReadKey(record, ["rows", segment]);

        // Assert
        Assert.Null(key);
    }

    [Theory]
    [InlineData("1\0")]
    [InlineData("1\0\0")]
    [InlineData("01")]
    [InlineData("2147483648")]
    public void ReadKey_InvalidArrayIndexAsAnObjectMemberName_ReturnsTheMemberValue(
        string segment
    )
    {
        // Arrange
        var record = RowsAndLabel(segment);

        // Act
        var key = ScimImportPath.ReadKey(record, ["labels", segment]);

        // Assert
        Assert.Equal("opaque", key);
    }

    private static JsonElement RowsAndLabel(
        string segment
    ) => JsonSerializer.SerializeToElement(
        new
        {
            rows = s_rows,
            labels = new Dictionary<string, string> { [segment] = "opaque" },
        });
}
