namespace Doka.Scim.Protocol.Bulk;

/// <summary>A POST in a mutually dependent component with its provider-assigned final resource identity.</summary>
[PublicAPI]
public sealed record ScimBulkCycleCommand(
    string ReservedId,
    ScimBulkCommand Command
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimBulkCycleCommand);
}
