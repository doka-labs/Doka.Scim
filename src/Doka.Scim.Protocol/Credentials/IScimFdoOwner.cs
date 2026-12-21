namespace Doka.Scim.Protocol.Credentials;

/// <summary>Imports the accepted voucher into the trusted owner under target-side ordering and deduplication.</summary>
[PublicAPI]
public interface IScimFdoOwner
{
    /// <summary>
    ///     Indicates whether uncertain results may safely be retried under target-side idempotency and sequencing.
    /// </summary>
    bool CanRepeatUnknown { get; }

    /// <summary>Validates current device, recipient, mapping, generation and credential-use authority.</summary>
    Task<bool> IsAuthorizedAsync(
        ScimTargetOperation operation,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Receives the exact accepted voucher; confirms only a verified durable import, separately from TO0 or TO2.
    /// </summary>
    Task<ScimFdoOwnerResult> ImportAsync(
        ScimTargetOperation operation,
        ReadOnlyMemory<byte> voucherPem,
        CancellationToken cancellationToken
    );
}
