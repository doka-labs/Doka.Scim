namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Stored message state referenced by the host-generated EF model.</summary>
[PublicAPI]
[EditorBrowsable(EditorBrowsableState.Never)]
public enum ScimDeliveryState
{
    /// <summary>Awaiting an eligible delivery attempt.</summary>
    Pending,

    /// <summary>Leased by an active worker.</summary>
    Claimed,

    /// <summary>The destination confirmed the effect.</summary>
    Confirmed,

    /// <summary>Delivery requires a corrective action.</summary>
    Blocked,

    /// <summary>The outcome of the attempt is uncertain.</summary>
    Unknown,

    /// <summary>A replacement has taken over the obligation.</summary>
    Superseded,

    /// <summary>An authorized recovery cancelled the delivery, or its source withdrew it before the target
    /// received it.</summary>
    Cancelled,
}
