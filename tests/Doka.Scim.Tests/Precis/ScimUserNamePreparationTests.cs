namespace Doka.Scim.Tests.Precis;

public sealed class ScimUserNamePreparationTests
{
    private static readonly ScimUserNamePreparation s_profile = new();

    public static TheoryData<string, string> ValidFullNameCases => new()
    {
        { "Juliet@example.com", "juliet@example.com" },
        { "First  LAST", "first  last" },
        { "Fußball", "fußball" },
        { "Straße", "straße" },
        { "ΟΔΟΣ", "οδος" },
        { "İ", $"i{(char)0x0307}" },
        { "Ｆｏｏ", "foo" },
        { $"A{(char)0x0308}", "ä" },
        { "ΟΣ", "ος" },
        { $"ΟΣ{(char)0x0301}Α", $"οσ{(char)0x0301}α" },
        { $"ب{(char)0x200C}ب", $"ب{(char)0x200C}ب" },
        { "カ・ナ", "カ・ナ" },
        { "אב abc", "אב abc" },
        { "l·l", "l·l" },
        { "\U00016ea0", "\U00016ebb" },
    };

    public static TheoryData<string> InvalidFullNameCases =>
    [
        "",
        " a",
        "a ",
        $"A{(char)0x3000}B",
        $"A{(char)0x00A0}B",
        "Ⅳ",
        "\U0001f600",
        $"a{(char)0x200D}b",
        "a·a",
        "・",
        "aא",
        "אa",
        "א!",
        "١٢",
        "ب1١",
        $"{(char)0x0378}",
        $"{(char)0x0000}",
    ];

    public static TheoryData<string, string> AnyUnicodeScalarCases => new()
    {
        { "", "" },
        { "  X ", "  x " },
        { "Ⅳ", "ⅳ" },
        { "Σ", "σ" },
        { "AΣ", "aς" },
        { "\U0001f600", "\U0001f600" },
        { $"{(char)0x3000}X", " x" },
        { "각", "각" },
    };

    [Theory]
    [MemberData(nameof(ValidFullNameCases))]
    public void GetComparisonKey_ValidFullName_ReturnsWidthFoldedLowercaseComposedKey(
        string input,
        string expected
    )
    {
        // Act
        var key = s_profile.GetComparisonKey(input);

        // Assert
        Assert.Equal(expected, key);
    }

    [Theory]
    [MemberData(nameof(InvalidFullNameCases))]
    public void GetComparisonKey_InvalidFullName_ThrowsWithoutEchoingInput(
        string input
    )
    {
        // Act
        var error = Record.Exception(() => s_profile.GetComparisonKey(input));

        // Assert
        var rejection = Assert.IsType<ArgumentException>(error);
        Assert.StartsWith("Invalid Unicode userName.", rejection.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(InvalidFullNameCases))]
    public void TryGetComparisonKey_InvalidFullName_ReturnsFalseWithoutAKey(
        string input
    )
    {
        // Act
        var valid = s_profile.TryGetComparisonKey(input, out var key);

        // Assert
        Assert.False(valid);
        Assert.Null(key);
    }

    [Theory]
    [MemberData(nameof(AnyUnicodeScalarCases))]
    public void GetFragmentComparisonKey_AnyUnicodeScalar_ReturnsKeyWithIndependentContext(
        string input,
        string expected
    )
    {
        // Act
        var key = s_profile.GetFragmentComparisonKey(input);

        // Assert
        Assert.Equal(expected, key);
    }

    [Fact]
    public void GetFragmentComparisonKey_LongCombiningRun_KeepsStableOrderWithinEachCombiningClass()
    {
        // Arrange
        const int runLength = 10000;
        var unsorted = new string((char)0x0315, runLength) + new string((char)0x0300, runLength);
        var expected = new string((char)0x0300, runLength) + new string((char)0x0315, runLength);

        // Act
        var key = s_profile.GetFragmentComparisonKey(unsorted);

        // Assert
        Assert.Equal(expected, key);
    }

    [Fact]
    public void GetComparisonKey_MalformedUtf16_ThrowsArgumentException()
    {
        // Arrange
        string input = new((char)0xd800, 1);

        // Act
        var error = Record.Exception(() => s_profile.GetComparisonKey(input));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void TryGetFragmentComparisonKey_MalformedUtf16_ReturnsFalseWithoutAKey()
    {
        // Arrange
        string input = new((char)0xd800, 1);

        // Act
        var valid = s_profile.TryGetFragmentComparisonKey(input, out var key);

        // Assert
        Assert.False(valid);
        Assert.Null(key);
    }

    [Fact]
    public void GetFragmentComparisonKey_MalformedUtf16_ThrowsArgumentException()
    {
        // Arrange
        string input = new((char)0xd800, 1);

        // Act
        var error = Record.Exception(() => s_profile.GetFragmentComparisonKey(input));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }
}
