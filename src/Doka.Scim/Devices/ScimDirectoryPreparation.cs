namespace Doka.Scim;

internal sealed class ScimDirectoryPreparation : IScimNormalizationData
{
    private readonly Dictionary<(int, int), int> _composition = [];
    private readonly Dictionary<int, int[]> _decomposition = [];
    private readonly Dictionary<int, int[]> _fold = [];
    private readonly PrecisNormalizer _normalizer;
    private readonly (int Flags, byte Combining)[] _properties;
    private readonly int[] _ranges;

    private ScimDirectoryPreparation()
    {
        using var stream =
            typeof(ScimDirectoryPreparation).Assembly.GetManifestResourceStream(
                "Doka.Scim.Devices.DirectoryUnicode32.txt")
            ?? throw new InvalidDataException("The directory character repertoire is not embedded.");

        using var reader = new StreamReader(stream);
        if (reader.ReadLine() != "3.2.0")
        {
            throw new InvalidDataException("Unexpected directory character repertoire.");
        }

        List<int> starts = [];
        var properties = new List<(int, byte)>();
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split(' ');
            var first = Hex(fields[1]);
            switch (fields[0])
            {
                case "F":
                    _fold.Add(
                        first,
                        fields
                            .Skip(2)
                            .Select(Hex)

                            // WHY: The fluent chain stays an explicit materialization instead of a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray()); break;
                case "D":
                    _decomposition.Add(
                        first,
                        fields
                            .Skip(2)
                            .Select(Hex)

                            // WHY: The fluent chain stays an explicit materialization instead of a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray()); break;
                case "C": _composition.Add((first, Hex(fields[2])), Hex(fields[3])); break;
                case "R":
                    starts.Add(first);
                    properties.Add((Hex(fields[2]), checked((byte)Hex(fields[3]))));
                    break;
                default: throw new InvalidDataException("Invalid directory character table.");
            }
        }

        _ranges = [.. starts];
        _properties = [.. properties];
        _normalizer = new PrecisNormalizer(this);
    }

    internal static ScimDirectoryPreparation Instance { get; } = new();

    public byte CombiningClass(
        int scalar
    ) => Properties(scalar)
        .Combining;

    public bool Decomposition(
        int scalar,
        [NotNullWhen(true)] out int[]? value
    ) => _decomposition.TryGetValue(scalar, out value);

    public bool Composition(
        int first,
        int second,
        out int composite
    ) => _composition.TryGetValue((first, second), out composite);

    internal string? Prepare(
        string text
    )
    {
        var mapped = new List<int>(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var flags = Properties(rune.Value)
                .Flags;

            if ((flags & 8) != 0)
            {
                continue;
            }

            if ((flags & 4) != 0)
            {
                mapped.Add(32);
            }
            else if (_fold.TryGetValue(rune.Value, out var fold))
            {
                mapped.AddRange(fold);
            }
            else
            {
                mapped.Add(rune.Value);
            }
        }

        var normalized = _normalizer.Normalize(mapped);
        var result = new StringBuilder(" ");
        var spaced = false;
        for (var i = 0; i < normalized.Count; i++)
        {
            var scalar = normalized[i];
            if ((Properties(scalar)
                        .Flags
                    & 1)
                != 0)
            {
                return null;
            }

            if (scalar == 32
                && (i + 1 == normalized.Count
                    || (Properties(normalized[i + 1])
                            .Flags
                        & 2)
                    == 0))
            {
                spaced = true;
                continue;
            }

            if (spaced && result.Length > 1)
            {
                result.Append("  ");
            }

            spaced = false;
            result.Append(new Rune(scalar));
        }

        return result
            .Append(' ')
            .ToString();
    }

    private (int Flags, byte Combining) Properties(
        int scalar
    )
    {
        var position = Array.BinarySearch(_ranges, scalar);

        return _properties[position >= 0
            ? position
            : ~position - 1];
    }

    private static int Hex(
        string value
    ) => int.Parse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
