namespace Doka.Scim;

/// <summary>Values derived from the registered Device schema definitions.</summary>
/// <remarks>
///     The derived values live in their own type so that they are computed after every definition of
/// <see cref="ScimDeviceSchemas" /> exists, independent of the declaration order of its members.
/// </remarks>
internal static class ScimDeviceSchemaIndex
{
    private static readonly FrozenSet<string> s_deviceExtensionIds = ScimDeviceSchemas
        .DeviceExtensions
        .Select(schema => schema.Id)
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> s_pairingIds = ScimDeviceSchemas
        .BlePairingMethods
        .Select(schema => schema.Id)
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    internal static ImmutableArray<ScimSchemaDefinition> All { get; } =
    [
        ScimDeviceSchemas.Device,
        ScimDeviceSchemas.EndpointApp,
        .. ScimDeviceSchemas.DeviceExtensions,
        .. ScimDeviceSchemas.BlePairingMethods,
    ];

    internal static bool IsResourceBaseAllowed(
        string id
    ) => !s_deviceExtensionIds.Contains(id) && !s_pairingIds.Contains(id);

    internal static bool IsResourceExtensionAllowed(
        string baseId,
        string extensionId
    ) => !s_pairingIds.Contains(extensionId)
        && (!s_deviceExtensionIds.Contains(extensionId) || baseId == ScimDeviceSchemas.Device.Id);
}
