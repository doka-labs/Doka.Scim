using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Doka.Scim.Tests.Precis;

public sealed class ScimNormalizationConformanceTests
{
    private const string VectorResource = "Doka.Scim.Tests.Precis.Normalization18.txt";

    // WHY: UAX #15 states the invariants per row c1..c5: NFC(c1) = NFC(c2) = NFC(c3) = c2,
    // NFC(c4) = NFC(c5) = c4, NFD(c1) = NFD(c2) = NFD(c3) = c3 and NFD(c4) = NFD(c5) = c5;
    // each entry names the expected column per input column.
    private static readonly int[] s_nfcColumns = [1, 1, 1, 3, 3];
    private static readonly int[] s_nfdColumns = [2, 2, 2, 4, 4];

    [Fact]
    public void ConformanceVectors_EmbeddedResource_IsPresent()
    {
        // Act
        using var stream = typeof(ScimNormalizationConformanceTests).Assembly.GetManifestResourceStream(VectorResource);

        // Assert
        Assert.NotNull(stream);
    }

    [Fact]
    public void ConformanceVectors_Unicode18File_HasEveryRowWithFiveColumns()
    {
        // Act
        var vectors = ReadVectors();

        // Assert
        Assert.All(vectors, sequences => Assert.Equal(5, sequences.Length));
        Assert.Equal(20171, vectors.Count);
    }

    [Fact]
    public void Normalize_EveryUnicode18Vector_ReturnsItsNfcColumn()
    {
        // Arrange
        var vectors = ReadVectors();
        var normalizer = new PrecisNormalizer(PrecisUnicodeData.Instance);

        // Act
        var composed = vectors
            .Select(sequences => sequences
                .Select(normalizer.Normalize)
                .ToArray())
            .ToArray();

        // Assert
        Assert.Equal(
            vectors
                .Select(sequences => s_nfcColumns
                    .Select(column => sequences[column])
                    .ToArray())

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            composed);
    }

    [Fact]
    public void DecomposeAndOrder_EveryUnicode18Vector_ReturnsItsNfdColumn()
    {
        // Arrange
        var vectors = ReadVectors();
        var normalizer = new PrecisNormalizer(PrecisUnicodeData.Instance);

        // Act
        var decomposed = vectors
            .Select(sequences => sequences
                .Select(normalizer.DecomposeAndOrder)
                .ToArray())
            .ToArray();

        // Assert
        Assert.Equal(
            vectors
                .Select(sequences => s_nfdColumns
                    .Select(column => sequences[column])
                    .ToArray())

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            decomposed);
    }

    private static List<List<int>[]> ReadVectors()
    {
        using var stream = typeof(ScimNormalizationConformanceTests).Assembly.GetManifestResourceStream(VectorResource)
            ?? throw new InvalidOperationException("The normalization vectors are not embedded.");

        using var reader = new StreamReader(stream);
        List<List<int>[]> vectors = [];
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            vectors.Add(
                line
                    .Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(Decode)

                    // WHY: The fluent chain stays an explicit materialization instead of a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());
        }

        return vectors;
    }

    private static List<int> Decode(
        string column
    ) => column
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(hex => int.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture))

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToList();
}
