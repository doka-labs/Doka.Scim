namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Recipient-side proof that an account incarnation has fenced earlier effects and actually applied a named
///     recovery effect.
/// </summary>
[PublicAPI]
public interface IScimAccountDeliveryProof
{
    /// <summary>Reads the current durable target fence for the specified recipient stream and account
    /// incarnation.</summary>
    Task<long?> ObserveFenceAsync(
        string stream,
        ScimAccountIdentity identity,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Confirms the durable target receipt and the current application effect for the supplied operation and
    ///     incarnation.
    /// </summary>
    Task<Guid?> ConfirmEffectAsync(
        ScimTargetOperation operation,
        string incarnation,
        CancellationToken cancellationToken
    );
}
