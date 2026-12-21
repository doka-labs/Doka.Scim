namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Host-owned adapter for an independently committed device access backend.</summary>
[PublicAPI]
public interface IScimDeviceNetworkBackend
{
    /// <summary>True only when deduplication and incarnation fencing make an unknown physical attempt safely
    /// repeatable.</summary>
    bool CanRepeatUnknown { get; }

    /// <summary>Checks current policy, ownership, link revision and service-specific authorization before any target
    /// effect.</summary>
    Task<bool> IsCurrentAsync(
        ScimDeviceWithdrawal withdrawal,
        CancellationToken cancellationToken
    );

    /// <summary>Atomically rechecks the fence at the backend, applies only the authorized withdrawal, and returns a
    /// durable receipt.
    /// A retry must reuse the original message identity. A null result denotes an unknown effect.</summary>
    Task<ScimDeviceWithdrawalProof?> WithdrawAsync(
        ScimDeviceWithdrawal withdrawal,
        CancellationToken cancellationToken
    );
}
