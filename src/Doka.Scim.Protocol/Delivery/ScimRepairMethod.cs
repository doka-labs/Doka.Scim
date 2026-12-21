namespace Doka.Scim.Protocol.Delivery;

/// <summary>Target-side recovery strategy, selected under current authorization and capability checks.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public enum ScimRepairMethod
{
    /// <summary>Original immutable owned deltas can now be applied in order.</summary>
    Redeliver,

    /// <summary>Reconcile the current authoritative state of all owned effects, including removals.</summary>
    Reconcile,

    /// <summary>
    ///     End the old operation after proving that every remaining obligation is satisfied or safely discharged.
    /// </summary>
    Cancel,
}
