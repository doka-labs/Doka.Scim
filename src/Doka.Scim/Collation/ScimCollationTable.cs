namespace Doka.Scim;

internal sealed class ScimCollationTable
{
    private readonly Dictionary<int, Contraction> _contractions = [];
    private readonly List<(int First, int Last, int Primary, int Trail)> _implicit = [];

    private readonly Dictionary<int, ScimCollationElement[]> _single = [];

    private ScimCollationTable()
    {
        using var stream =
            typeof(ScimCollationTable).Assembly.GetManifestResourceStream("Doka.Scim.Collation.Weights18.txt")
            ?? throw new InvalidDataException("Missing Unicode 18 collation weights.");

        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("I ", StringComparison.Ordinal))
            {
                var fields = line[2..]
                    .Split(' ')
                    .Select(Hex)
                    .ToArray();

                _implicit.Add((fields[0], fields[1], fields[2], fields[3]));
                continue;
            }

            var divider = line.IndexOf(';', StringComparison.Ordinal);
            var codePoints = line[..divider]
                .Split(' ')
                .Select(Hex)
                .ToArray();

            var elements = line[(divider + 1)..]
                .Split(' ')
                .Select(ParseElement)
                .ToArray();

            if (codePoints.Length == 1)
            {
                _single.Add(codePoints[0], elements);
                continue;
            }

            var node = GetOrCreate(_contractions, codePoints[0]);
            foreach (var cp in codePoints.AsSpan(1))
            {
                node = GetOrCreate(node.Next, cp);
            }

            node.Elements = elements;
        }
    }

    internal static ScimCollationTable Instance { get; } = new();

    internal List<ScimCollationElement> Map(
        List<int> text
    )
    {
        var result = new List<ScimCollationElement>(text.Count);
        var skipped = new bool[text.Count];
        var nextClass = new int[text.Count];
        var classes = new byte[text.Count];
        var properties = PrecisUnicodeData.Instance;
        for (var i = text.Count - 1; i >= 0; i--)
        {
            classes[i] = properties.CombiningClass(text[i]);
            nextClass[i] = i + 1 < text.Count && classes[i] == classes[i + 1]
                ? nextClass[i + 1]
                : i + 1;
        }

        for (var i = 0; i < text.Count; i++)
        {
            if (skipped[i])
            {
                continue;
            }

            var first = text[i];
            _single.TryGetValue(first, out var elements);
            if (_contractions.TryGetValue(first, out var root))
            {
                var match = root;
                var cursor = root;
                var end = i;
                var index = i + 1;

                // WHY: UTS #10 S2.1 requires the longest contiguous match, including paths with unmapped intermediate
                // prefixes.
                for (; index < text.Count; index++)
                {
                    if (skipped[index])
                    {
                        continue;
                    }

                    if (!cursor.Next.TryGetValue(text[index], out var child))
                    {
                        break;
                    }

                    cursor = child;
                    if (child.Elements is not null)
                    {
                        end = index;
                        match = child;
                        elements = child.Elements;
                    }
                }

                // WHY: Under NFD, a skipped combining class blocks successive marks of the same class.
                // Jump directly to the next class so long runs of equal-class marks remain linear.
                for (index = end + 1; index < text.Count && match.Next.Count > 0 && classes[index] != 0;)
                {
                    if (skipped[index])
                    {
                        index++;
                    }
                    else if (match.Next.TryGetValue(text[index], out var child)
                        && child.Elements is not null)
                    {
                        skipped[index++] = true;
                        match = child;
                        elements = child.Elements;
                    }
                    else
                    {
                        index = nextClass[index];
                    }
                }

                i = end;
            }

            if (elements is null)
            {
                AppendImplicit(first, result);
            }
            else
            {
                result.AddRange(elements);
            }
        }

        return result;
    }

    private void AppendImplicit(
        int cp,
        List<ScimCollationElement> result
    )
    {
        var primary = 0xFBC0 + (cp >> 15);
        var trail = 0x8000 | (cp & 0x7fff);

        // WHY: The list is indexable, so it is walked by index as preferred for collections that are not
        // arrays or spans.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var i = 0; i < _implicit.Count; i++)
        {
            var range = _implicit[i];
            if (cp < range.First)
            {
                break;
            }

            if (cp <= range.Last)
            {
                primary = range.Primary;
                trail = range.Trail + (cp - range.First);
                break;
            }
        }

        result.Add(new ScimCollationElement((ushort)primary, 0x20, 2));
        result.Add(new ScimCollationElement((ushort)trail, 0, 0));
    }

    private static Contraction GetOrCreate(
        Dictionary<int, Contraction> map,
        int cp
    )
    {
        if (!map.TryGetValue(cp, out var node))
        {
            node = new Contraction();
            map.Add(cp, node);
        }

        return node;
    }

    private static ScimCollationElement ParseElement(
        string value
    )
    {
        var fields = value.Split('.');
        return new ScimCollationElement((ushort)Hex(fields[0]), (ushort)Hex(fields[1]), (ushort)Hex(fields[2]));
    }

    private static int Hex(
        string value
    ) => int.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private sealed class Contraction
    {
        internal Dictionary<int, Contraction> Next { get; } = [];
        internal ScimCollationElement[]? Elements { get; set; }
    }
}
