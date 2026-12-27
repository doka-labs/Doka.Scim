namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reasons recorded on voucher transfers and on the delivery messages that carry them.</summary>
internal static class ScimFdoTransferReasons
{
    /// <summary>The owner is no longer authorized to receive the voucher.</summary>
    internal const string Unauthorized = "authorization";

    /// <summary>The owner confirmed the import.</summary>
    internal const string Confirmed = "confirmed";

    /// <summary>A verified target effect resolved the delivery without a receipt of the owner.</summary>
    internal const string Reconciled = "reconciled";

    /// <summary>A recovery superseded or cancelled the delivery.</summary>
    internal const string Retired = "retired";

    /// <summary>The lifetime of the voucher copy ended.</summary>
    internal const string Expired = "transfer-expired";

    /// <summary>The voucher copy is absent although its lifetime has not ended.</summary>
    internal const string Missing = "transfer-missing";

    /// <summary>No route is proven for the transfer, or it belongs to another route.</summary>
    internal const string Unassigned = "transfer-unassigned";

    /// <summary>The voucher copy cannot be opened, for example because its protection key is lost or revoked.</summary>
    internal const string Unreadable = "transfer-unreadable";

    /// <summary>The Device no longer holds this voucher: it was replaced, removed or deleted with the
    /// Device.</summary>
    internal const string Withdrawn = "voucher-withdrawn";
}
