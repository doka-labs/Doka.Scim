namespace Doka.Scim;

internal sealed class ScimPasswordBlocklistIndex
{
    internal const int Length = 20571118;
    private const int Entries = 1636548;
    private const string Digest = "F5CA5CA4C845A6256235F6C57BBB00BB5027425E3955C35CCDCAE28F9A56741F";
    private readonly byte[] _image;

    private ScimPasswordBlocklistIndex(
        byte[] image
    )
    {
        _image = image;
    }

    internal static ScimPasswordBlocklistIndex LoadEmbedded()
    {
        using var resource =
            typeof(ScimPasswordBlocklistIndex).Assembly.GetManifestResourceStream("Doka.Scim.Credentials.Blocklist")
            ?? throw new InvalidDataException("The selected password policy data is missing.");

        using var decoder = new FromBase64Transform();
        using var compressed = new CryptoStream(resource, decoder, CryptoStreamMode.Read);
        using var data = new GZipStream(compressed, CompressionMode.Decompress);

        return Read(data);
    }

    internal static ScimPasswordBlocklistIndex Read(
        Stream data
    )
    {
        var image = GC.AllocateUninitializedArray<byte>(Length);
        data.ReadExactly(image);
        if (data.ReadByte() != -1
            || !image
                .AsSpan(0, 8)
                .SequenceEqual("DSBL1801"u8)
            || BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(8)) != Entries
            || Convert.ToHexString(SHA256.HashData(image)) != Digest)
        {
            throw new InvalidDataException("Incompatible or damaged SCIM password policy data.");
        }

        var index = new ScimPasswordBlocklistIndex(image);
        var strict = new UTF8Encoding(false, true);
        var start = index.Offset(0);
        if (start != 12 + (Entries + 1) * 4
            || index.Offset(Entries) != image.Length)
        {
            throw new InvalidDataException("Invalid password policy directory.");
        }

        ReadOnlySpan<byte> previous = [];
        for (var i = 0; i < Entries; i++)
        {
            var end = index.Offset(i + 1);
            if (end <= start
                || end > image.Length)
            {
                throw new InvalidDataException("Invalid password policy boundary.");
            }

            var key = image.AsSpan(start, end - start);
            if (previous.SequenceCompareTo(key) >= 0)
            {
                throw new InvalidDataException("Invalid password policy order.");
            }

            _ = strict.GetCharCount(key);
            previous = key;
            start = end;
        }

        return index;
    }

    internal bool Contains(
        ReadOnlySpan<byte> key
    )
    {
        var begin = 0;
        var end = Entries;
        while (begin < end)
        {
            var position = begin + ((end - begin) >> 1);
            var start = Offset(position);
            var order = key.SequenceCompareTo(_image.AsSpan(start, Offset(position + 1) - start));
            if (order == 0)
            {
                return true;
            }

            if (order < 0)
            {
                end = position;
            }
            else
            {
                begin = position + 1;
            }
        }

        return false;
    }

    private int Offset(
        int index
    ) => BinaryPrimitives.ReadInt32LittleEndian(_image.AsSpan(12 + index * 4));
}
