namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Internal continuation position in the effective order; protect and bind it before transport.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed record ScimSearchPosition(
    string? SortValue,
    string IdKey,
    string? ViewState = null
)
{
    /// <inheritdoc />
    public override string ToString() => nameof(ScimSearchPosition);
}
