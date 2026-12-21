namespace Doka.Scim.Protocol.Delivery;

/// <summary>Recipient capability for safe repair, version fencing and explicit host administration.</summary>
[PublicAPI]
public interface IScimTargetRecovery
{
    /// <summary>
    ///     Authorizes the effective repair intent, target incarnation, current field ownership, and every
    ///     nonreplaceable
    ///     obligation before values are released.
    /// </summary>
    Task<bool> IsAuthorizedAsync(
        ScimRepairRequest request,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Applies or reconciles one stable intent and returns proof only after its effective owned state and
    ///     late-write exclusion have been verified.
    /// </summary>
    Task<ScimRepairProof?> RepairAsync(
        ScimRepairRequest request,
        IReadOnlyList<ScimRepairItem> inputs,
        CancellationToken cancellationToken
    );

    /// <summary>Checks a separate administrator's grant for a named intervention.</summary>
    bool CanManage(
        ScimProvisioningScope administrator,
        ScimTargetOperation affected
    );
}
