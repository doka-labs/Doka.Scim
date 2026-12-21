namespace Doka.Scim;

internal sealed class PrecisUnicodeData : IScimNormalizationData
{
    private readonly Dictionary<int, int[]> _canonical = [];
    private readonly Dictionary<int, int[]> _lower = [];
    private readonly Dictionary<(int First, int Second), int> _pairs = [];
    private readonly PrecisScalar[] _ranges;

    private readonly int[] _starts;
    private readonly Dictionary<int, int[]> _width = [];

    private PrecisUnicodeData()
    {
        using var stream =
            typeof(PrecisUnicodeData).Assembly.GetManifestResourceStream("Doka.Scim.Precis.Unicode18.txt")
            ?? throw new InvalidDataException("Missing Unicode character database.");

        using var reader = new StreamReader(stream);
        if (reader.ReadLine() != "18.0.0")
        {
            throw new InvalidDataException("Unexpected Unicode character database version.");
        }

        List<int> starts = [];
        List<PrecisScalar> ranges = [];
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split(' ');
            var first = Hex(fields[1]);
            if (fields[0] == "R")
            {
                starts.Add(first);
                ranges.Add(
                    new PrecisScalar(
                        byte.Parse(fields[2], CultureInfo.InvariantCulture),
                        byte.Parse(fields[3], CultureInfo.InvariantCulture),
                        fields[4],
                        fields[5][0],
                        fields[6],
                        fields[7] == "1",
                        fields[8] == "1",
                        byte.Parse(fields[9], CultureInfo.InvariantCulture),
                        fields[10] == "1"));
            }
            else if (fields[0] == "C")
            {
                _pairs.Add((first, Hex(fields[2])), Hex(fields[3]));
            }
            else
            {
                var target = fields[0] switch
                {
                    "D" => _canonical,
                    "L" => _lower,
                    "W" => _width,
                    _ => throw new InvalidDataException("Invalid Unicode mapping."),
                };

                target.Add(
                    first,
                    fields
                        .Skip(2)
                        .Select(Hex)

                        // WHY: The fluent chain stays an explicit materialization instead of a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray());
            }
        }

        _starts = [.. starts];
        _ranges = [.. ranges];
    }

    internal static PrecisUnicodeData Instance { get; } = new();

    public byte CombiningClass(
        int scalar
    ) => Properties(scalar)
        .CombiningClass;

    public bool Decomposition(
        int scalar,
        [NotNullWhen(true)] out int[]? value
    ) => _canonical.TryGetValue(scalar, out value);

    public bool Composition(
        int first,
        int second,
        out int composite
    ) => _pairs.TryGetValue((first, second), out composite);

    internal PrecisScalar Properties(
        int scalar
    )
    {
        var position = Array.BinarySearch(_starts, scalar);

        return _ranges[position >= 0
            ? position
            : ~position - 1];
    }

    internal int MapWidth(
        int scalar
    ) => _width.TryGetValue(scalar, out var mapped)
        ? mapped[0]
        : scalar;

    internal void Lower(
        int scalar,
        List<int> result
    )
    {
        if (_lower.TryGetValue(scalar, out var mapped))
        {
            result.AddRange(mapped);
        }
        else
        {
            result.Add(scalar);
        }
    }

    private static int Hex(
        string value
    ) => int.Parse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
