#:project ../../src/Doka.Scim/Doka.Scim.csproj

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Doka.Scim;

if (args.Length != 2)
{
    throw new ArgumentException("Expected the pinned input file and output Base64 resource path.");
}

var source = File.ReadAllBytes(args[0]);
const string sourceHash = "B14B8B3AFD540E43C673F2B3EE9C96028564FB04EC59259A18DC5C417A2FCA73";
if (Convert.ToHexString(SHA256.HashData(source)) != sourceHash || source.Length != 15924603)
{
    throw new InvalidDataException("Unexpected source snapshot.");
}

var utf8 = new UTF8Encoding(false, true);
var prep = new ScimPasswordPreparation();
var keys = new HashSet<string>(StringComparer.Ordinal);
int count = 0;
int rejected = 0;

using var lines = new StringReader(utf8.GetString(source));
while (lines.ReadLine() is { } line)
{
    count++;
    try
    {
        using var prepared = prep.PrepareForComparison(line);
        keys.Add(ScimStringComparison.GetKey(utf8.GetString(prepared.GetUtf8Bytes()), false));
    }
    catch (ArgumentException)
    {
        rejected++;
    }
}

var entries = keys.Select(s => utf8.GetBytes(s)).ToArray();
Array.Sort(entries, (a, b) => a.AsSpan().SequenceCompareTo(b));

int header = checked(12 + (entries.Length + 1) * 4);
var data = new byte[checked(header + entries.Sum(entry => entry.Length))];
"DSBL1801"u8.CopyTo(data);
BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), entries.Length);

int end = header;
for (int i = 0; i < entries.Length; i++)
{
    BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(12 + 4 * i), end);
    entries[i].CopyTo(data, end);
    end += entries[i].Length;
}

BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(header - 4), end);

using var compressed = new MemoryStream();
using (var gzip = new GZipStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
{
    gzip.Write(data);
}

var encoded = Convert.ToBase64String(compressed.ToArray(), Base64FormattingOptions.InsertLineBreaks)
    .Replace("\r\n", "\n", StringComparison.Ordinal);

File.WriteAllText(args[1], encoded + "\n", Encoding.ASCII);

var digest = Convert.ToHexString(SHA256.HashData(data));
Console.WriteLine(
    $"lines={count} rejected={rejected} unique={entries.Length} decodedBytes={data.Length} sha256={digest}");
