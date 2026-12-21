namespace Doka.Scim.Protocol.Importing;

/// <summary>One record of a source file: its one-based position and its field object.</summary>
/// <param name="Position">The one-based position of the record in the file.</param>
/// <param name="Fields">The fields of the record as one JSON object.</param>
[PublicAPI]
public sealed record ScimSourceRow(
    long Position,
    JsonElement Fields
)
{
    /// <summary>Reads a JSON array of record objects with duplicate detection and strict UTF-8.</summary>
    /// <exception cref="ScimProtocolException">The input is not one JSON array.</exception>
    public static ImmutableArray<ScimSourceRow> ReadJsonArray(
        ReadOnlyMemory<byte> utf8,
        int maxDepth = 64
    )
    {
        using var document = ScimJsonInput.Read(utf8, maxDepth);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "Expected one array of records.");
        }

        return document
            .RootElement
            .EnumerateArray()
            .Select((record, index) => new ScimSourceRow(index + 1, record.Clone()))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToImmutableArray();
    }

    /// <inheritdoc />
    public override string ToString() => nameof(ScimSourceRow);
}
