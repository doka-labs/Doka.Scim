namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Stages FDO Owner admission or qualified local processing in the current transaction.</summary>
/// <remarks>
///     The handler must stage a real host effect or durable delivery intent. Independent delivery occurs after
///     commit.
/// </remarks>
[PublicAPI]
public interface IScimFdoVoucherProcessor
{
    /// <summary>Stages the FDO voucher under the trusted device binding. The supplied bytes expire on return.</summary>
    Task StageAsync(
        DbContext context,
        ScimProvisioningScope scope,
        string resourceId,
        ReadOnlyMemory<byte> voucherPem,
        CancellationToken cancellationToken
    );

    /// <summary>Stages the voucher for the specific collection selected by the resource writer.</summary>
    Task StageAsync(
        DbContext context,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        string resourceId,
        ReadOnlyMemory<byte> voucherPem,
        CancellationToken cancellationToken
    ) => StageAsync(context, scope, resourceId, voucherPem, cancellationToken);
}
