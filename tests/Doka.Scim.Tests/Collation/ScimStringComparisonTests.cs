using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Doka.Scim.Tests.Collation;

public sealed class ScimStringComparisonTests
{
    private const string VectorResource = "Doka.Scim.Tests.Collation.Uca18Cases.txt";

    public static TheoryData<string, string> CodePointPairs => new()
    {
        { "B", "a" },
        { "1", "12" },
        { "", $"{(char)0x0000}" },
        { $"{(char)0x007F}", $"{(char)0x0080}" },
        { $"{(char)0x07FF}", $"{(char)0x0800}" },
        { $"{(char)0xD7FF}", $"{(char)0xE000}" },
        { $"{(char)0xFFFF}", "\U00010000" },
        { "a", $"a{(char)0x0000}" },
    };

    [Theory]
    [MemberData(nameof(FoldEquivalentTexts))]
    public void GetKey_CaseInsensitiveFoldEquivalentTexts_ReturnsSameKey(
        string left,
        string right
    )
    {
        // Act
        var leftKey = ScimStringComparison.GetKey(left, false);
        var rightKey = ScimStringComparison.GetKey(right, false);

        // Assert
        Assert.Equal(leftKey, rightKey);
    }

    [Theory]
    [MemberData(nameof(FoldEquivalentTexts))]
    public void GetKey_CaseExactFoldEquivalentTexts_ReturnsDifferentKeys(
        string left,
        string right
    )
    {
        // Act
        var leftKey = ScimStringComparison.GetKey(left, true);
        var rightKey = ScimStringComparison.GetKey(right, true);

        // Assert
        Assert.NotEqual(leftKey, rightKey);
    }

    [Theory]
    [InlineData("Ａ")]
    [InlineData("à")]
    public void GetKey_CompatibilityWidthOrAccentVariant_ReturnsKeyDistinctFromBaseLetter(
        string variant
    )
    {
        // Act
        var variantKey = ScimStringComparison.GetKey(variant, false);
        var baseKey = ScimStringComparison.GetKey("a", false);

        // Assert
        Assert.NotEqual(variantKey, baseKey);
    }

    [Fact]
    public void CompareKeys_CanonicallyEquivalentTexts_OrdersByOriginalScalars()
    {
        // Act
        var order = ScimStringComparison.CompareKeys("é", $"e{(char)0x0301}");

        // Assert
        Assert.True(order > 0);
    }

    [Fact]
    public void CompareKeys_EmptyTextAndNulCharacter_OrdersEmptyTextFirst()
    {
        // Act
        var order = ScimStringComparison.CompareKeys("", "\0");

        // Assert
        Assert.True(order < 0);
    }

    [Theory]
    [MemberData(nameof(CodePointPairs))]
    public void CompareKeys_CodePointOrder_OrdersByScalarValue(
        string lower,
        string higher
    )
    {
        // Act
        var order = ScimStringComparison.CompareKeys(lower, higher, ScimTextOrder.CodePoint);

        // Assert
        Assert.True(order < 0);
    }

    [Theory]
    [InlineData("a", "B")]
    [InlineData("a", "A")]
    public void CompareKeys_UnicodeCollationOrder_OrdersCaseOnlyBetweenEqualLetters(
        string lower,
        string higher
    )
    {
        // Act
        var order = ScimStringComparison.CompareKeys(lower, higher, ScimTextOrder.UnicodeCollation);

        // Assert
        Assert.True(order < 0);
    }

    [Fact]
    public void GetSortKey_UndefinedOrder_ThrowsArgumentOutOfRangeException()
    {
        // Act
        var error = Record.Exception(() => ScimStringComparison.GetSortKey("a", (ScimTextOrder)7));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public void CompareKeys_SameText_ReturnsZero()
    {
        // Act
        var order = ScimStringComparison.CompareKeys("a", "a");

        // Assert
        Assert.Equal(0, order);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetKey_UnpairedSurrogate_ThrowsArgumentException(
        bool caseExact
    )
    {
        // Arrange
        string invalid = new((char)0xd800, 1);

        // Act
        var error = Record.Exception(() => ScimStringComparison.GetKey(invalid, caseExact));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void GetSortKey_UnpairedSurrogate_ThrowsArgumentException()
    {
        // Arrange
        string invalid = new((char)0xd800, 1);

        // Act
        var error = Record.Exception(() => ScimStringComparison.GetSortKey(invalid));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void GetKey_EveryScalar_MatchesIndependentUnicode18FoldDigest()
    {
        // Arrange
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[4];

        // Act
        for (var scalar = 0; scalar <= 0x10ffff; scalar++)
        {
            if (!Rune.IsValid(scalar))
            {
                continue;
            }

            var text = ScimStringComparison.GetKey(char.ConvertFromUtf32(scalar), false);
            var bytes = Encoding.UTF8.GetBytes(text);
            BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            digest.AppendData(length);
            digest.AppendData(bytes);
        }

        // Assert
        Assert.Equal(
            "FFF59258A93802052644A476427FC9EECF6C8F0E36DC1BF6A62648ED2E62881F",
            Convert.ToHexString(digest.GetHashAndReset()));
    }

    [Fact]
    public void CollationVectors_EmbeddedResource_IsPresent()
    {
        // Act
        using var stream = typeof(ScimStringComparisonTests).Assembly.GetManifestResourceStream(VectorResource);

        // Assert
        Assert.NotNull(stream);
    }

    [Fact]
    public void GetSortKey_EveryOfficialNonIgnorableVector_MatchesPrimarySecondaryAndTertiaryWeights()
    {
        // Arrange
        using var stream = typeof(ScimStringComparisonTests).Assembly.GetManifestResourceStream(VectorResource)
            ?? throw new InvalidOperationException("The collation vectors are not embedded.");

        using var reader = new StreamReader(stream);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var count = 0;

        // Act
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            var text = string.Concat(
                line
                    .Split(' ')
                    .Select(s => char.ConvertFromUtf32(
                        int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture))));

            var key = ScimStringComparison.GetSortKey(text);
            var size = 0;
            var separators = 0;
            while (separators != 3)
            {
                if (BinaryPrimitives.ReadUInt16BigEndian(key.AsSpan(size)) == 0)
                {
                    separators++;
                }

                size += 2;
            }

            digest.AppendData(key.AsSpan(0, size));
            count++;
        }

        // Assert
        Assert.Equal(212036, count);
        Assert.Equal(
            "BCBEDAE37B6AC9D1F46B0D78C529A2FDED90B574383AD739F8C578FC27D62A4C",
            Convert.ToHexString(digest.GetHashAndReset()));
    }

    public static TheoryData<string, string> FoldEquivalentTexts() => new()
    {
        { "Straße", "STRASSE" },
        { "maß", "MASS" },
        { "K", "k" },
        { "ẞ", "ss" },
        { "ς", "σ" },
        { "Å", $"A{(char)0x030A}" },
        { "ﬃ", "ffi" },
        { "ᾈ", $"α{(char)0x0313}ι" },
    };
}
