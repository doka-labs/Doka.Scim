namespace Doka.Scim.Protocol.Accounts;

public sealed partial class ScimAccountPolicy
{
    /// <summary>
    ///     Identifies the rules of this generation. A delegate counts only as present or absent; the host versions its
    ///     implementation through the generation.
    /// </summary>
    /// <remarks>
    ///     WHY: The policy is immutable after its initializer, but the initializer runs after the constructor, so the
    ///     value is computed on first use. Concurrent first readers compute the same value.
    /// </remarks>
    [field: MaybeNull]
    internal string Fingerprint => field ??= Convert.ToHexString(
        SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    Tenant,
                    Target,
                    Generation,
                    LinkedTenants = LinkedTenants.Order(StringComparer.Ordinal),
                    LeadingSource,
                    LeadingTenant,
                    Takeover = Takeover is null
                        ? null
                        : new
                        {
                            Takeover.Key.Schema,
                            Takeover.Key.Attribute,
                            Takeover.Key.SubAttribute,
                            Inventories = Takeover
                                .Inventories
                                .Select(inventory => new
                                {
                                    inventory.Tenant,
                                    inventory.Source,
                                })
                                .OrderBy(inventory => inventory.Tenant, StringComparer.Ordinal)
                                .ThenBy(inventory => inventory.Source, StringComparer.Ordinal),
                        },
                    Rights = Rights
                        .Select(rule => new
                        {
                            Tenant = TenantOf(rule),
                            rule.Source,
                            rule.GroupId,
                            rule.MappingId,
                            rule.Right,
                            rule.IncludeIndirect,
                        })
                        .OrderBy(rule => rule.Tenant, StringComparer.Ordinal)
                        .ThenBy(rule => rule.Source, StringComparer.Ordinal)
                        .ThenBy(rule => rule.GroupId, StringComparer.Ordinal)
                        .ThenBy(rule => rule.MappingId, StringComparer.Ordinal)
                        .ThenBy(rule => rule.Right, StringComparer.Ordinal),
                    NewAccountActive,
                    ExistingAccountActive,
                    RemovedActiveStatus,
                    LostLeaderStatus,
                    PauseWhenInactive,
                    RetainPauseWhenMissing,
                    IncludeWhenMissing,
                    AutomaticallyRelink,
                    DeleteOwnedAccountOnLastSource,
                    WithdrawnRights,
                    TransferWithdrawnRightsOnDetach,
                    DetachMarker,
                    DeletionMarker,
                    ReleaseDeletionOriginToTarget,
                    HandoverStatus = HandoverStatus is not null,
                    AggregateStatus = AggregateStatus is not null,
                    AggregateRights = AggregateRights is not null,
                })));
}
