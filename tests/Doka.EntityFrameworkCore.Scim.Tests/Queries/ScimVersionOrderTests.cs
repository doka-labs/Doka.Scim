using System.Numerics;

namespace Doka.EntityFrameworkCore.Scim.Tests.Queries;

public sealed class ScimVersionOrderTests
{
    private static readonly string s_min = ScimResourceVersion.Tag(new string('0', 64), new string('0', 64));

    private static readonly string s_max = ScimResourceVersion.Tag(new string('f', 64), new string('f', 64));

    [Theory]
    [InlineData(ScimTextOrder.CodePoint)]
    [InlineData(ScimTextOrder.UnicodeCollation)]
    public void LowerBound_GeneratedLiteralCorpus_AgreesWithTheFullComparisonAtBothNeighbors(
        ScimTextOrder order
    )
    {
        // Arrange
        var literals = GenerateLiterals(new Random(7644));

        // Act
        var bounds = literals
            .Select(literal => (Literal: literal, Lower: ScimVersionOrder.LowerBound(literal, order)))
            .ToArray();

        // Assert
        var unbounded = bounds
            .Where(bound => bound.Lower is null)
            .Select(bound => bound.Literal)
            .ToArray();

        var bounded = bounds
            .Where(bound => bound.Lower is not null)
            .Select(bound => (bound.Literal, Lower: bound.Lower ?? string.Empty))
            .ToArray();

        Assert.All(unbounded, literal => Assert.True(ScimStringComparison.CompareKeys(s_max, literal, order) < 0));
        Assert.All(bounded, bound => Assert.True(ScimSearchMetadata.IsVersionTag(bound.Lower)));
        Assert.All(
            bounded,
            bound => Assert.True(ScimStringComparison.CompareKeys(bound.Lower, bound.Literal, order) >= 0));

        Assert.All(
            bounded.Where(bound => bound.Lower != s_min),
            bound => Assert.True(ScimStringComparison.CompareKeys(PreviousTag(bound.Lower), bound.Literal, order) < 0));
    }

    private static List<string> GenerateLiterals(
        Random random
    )
    {
        var fragments = new[]
        {
            "",
            ".",
            "A",
            "F",
            $"{(char)0x0000}",
            $"{(char)0x034F}",
            $"{(char)0x0301}",
            "\u00E9",
            $"e{(char)0x0301}",
            "\u0E40\u0E01",
            "\uFF41",
            "\u00DF",
            "\U0001F600",
            $"{(char)0xDBFF}{(char)0xDFFF}",
            "\uFB03",
            $"{(char)0x200C}",
        };

        var literals = new List<string>
        {
            "",
            s_min,
            s_max,
            s_max + $"{(char)0x0000}",
            s_min[..^1],
            s_max[..^1],
            s_min.ToUpperInvariant(),
        };

        for (var i = 0; i < 512; i++)
        {
            var bytes = new byte[64];
            random.NextBytes(bytes);
            var hex = Convert.ToHexStringLower(bytes);
            var tag = ScimResourceVersion.Tag(hex[..64], hex[64..]);
            var position = random.Next(tag.Length + 1);
            var fragment = fragments[random.Next(fragments.Length)];
            literals.Add(
                (i % 4) switch
                {
                    0 => tag[..position] + fragment,
                    1 => tag.Insert(position, fragment),
                    2 => tag[..position] + fragment + tag[Math.Min(position + 1, tag.Length)..],
                    _ => tag,
                });
        }

        return literals;
    }

    /// <summary>Gets the version tag directly below the given one.</summary>
    private static string PreviousTag(
        string tag
    )
    {
        var number = BigInteger.Parse(
            "0" + tag[1..65] + tag[66..130],
            NumberStyles.HexNumber,
            CultureInfo.InvariantCulture);

        var previous = Convert
            .ToHexStringLower((number - 1).ToByteArray(isUnsigned: true, isBigEndian: true))
            .PadLeft(128, '0');

        return ScimResourceVersion.Tag(previous[..64], previous[64..]);
    }
}
