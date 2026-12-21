namespace Doka.Scim.Protocol.Delivery;

/// <summary>
///     Identifies one affected operation. Values are supplied only for explicitly authorized redelivery.
///     Reconciliation resolves current owned state.
/// </summary>
[PublicAPI]
public sealed record ScimRepairItem(
    ScimTargetOperation Operation,
    JsonElement Values
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimRepairItem);
}
