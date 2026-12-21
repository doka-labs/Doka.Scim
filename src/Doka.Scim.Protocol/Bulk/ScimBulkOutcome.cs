namespace Doka.Scim.Protocol.Bulk;

/// <summary>Committed result containing only the representation already authorized for this caller.</summary>
[PublicAPI]
public sealed record ScimBulkOutcome(
    int Status,
    string? Location,
    string? ResourceId,
    string? Version,
    JsonElement? Response
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimBulkOutcome);
}
