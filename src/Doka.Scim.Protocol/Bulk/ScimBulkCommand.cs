namespace Doka.Scim.Protocol.Bulk;

/// <summary>One resolved operation submitted through the ordinary resource pipeline.</summary>
[PublicAPI]
public sealed record ScimBulkCommand(
    string Method,
    ScimResourceTypeDefinition ResourceType,
    string? ResourceId,
    JsonElement? Data,
    string? Version
)
{
    /// <summary>Position in the original Bulk request when resolved by the executor.</summary>
    public int? OriginalIndex { get; init; }

    internal byte[] CopyDataUtf8() => Data is { } body
        ? JsonMarshal
            .GetRawUtf8Value(body)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : [];

    /// <inheritdoc />
    public override string ToString() => nameof(ScimBulkCommand);
}
