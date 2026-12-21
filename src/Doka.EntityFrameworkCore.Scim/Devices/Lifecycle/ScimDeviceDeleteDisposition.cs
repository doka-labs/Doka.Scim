namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Outcome of evaluating one target's owned contribution under its current network policy.</summary>
[PublicAPI]
public enum ScimDeviceDeleteDisposition
{
    /// <summary>The host has no qualified decision about the contribution or a further effect.</summary>
    Unassessed,

    /// <summary>The host staged removal of its exact SCIM-owned contribution in the shared transaction.</summary>
    WithdrawnLocally,

    /// <summary>The host proved that this target requires no further network effect and its owned contribution is
    /// absent.</summary>
    NoFurtherEffect,

    /// <summary>An independent backend must verify and withdraw the versioned contribution.</summary>
    RequiresBackend,
}
