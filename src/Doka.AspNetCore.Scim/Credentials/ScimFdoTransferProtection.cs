namespace Doka.AspNetCore.Scim.Credentials;

/// <summary>Uses the qualified host key ring and the original absolute voucher-transfer deadline.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimFdoTransferProtection : IScimFdoTransferProtection
{
    private readonly IDataProtectionProvider _provider;

    /// <summary>Creates the protection on the key ring of the host.</summary>
    /// <param name="provider">
    ///     The key ring that seals the voucher copies. The delivery worker needs the ring of the writing host.
    /// </param>
    public ScimFdoTransferProtection(
        IDataProtectionProvider provider
    )
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    /// <inheritdoc />
    public byte[] Protect(
        ScimFdoTransferBinding binding,
        byte[] pem
    )
    {
        ArgumentNullException.ThrowIfNull(pem);

        return Protector(binding)
            .Protect(pem, binding.Expires);
    }

    /// <inheritdoc />
    public byte[] Unprotect(
        ScimFdoTransferBinding binding,
        byte[] envelope
    )
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(envelope);

        var bytes = Protector(binding)
            .Unprotect(envelope, out var expires);

        if (expires != binding.Expires)
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw new CryptographicException("Invalid voucher operation deadline.");
        }

        return bytes;
    }

    private ITimeLimitedDataProtector Protector(
        ScimFdoTransferBinding binding
    )
    {
        ArgumentNullException.ThrowIfNull(binding);

        return _provider
            .CreateRetainedProtector(
                "Doka.Scim.FdoOwnerTransfer.v1",
                binding.Tenant,
                binding.Source,
                binding.Actor,
                binding.ResourceId,
                binding.OperationId,
                binding.Owner,
                binding.Mapping,
                binding.Generation.ToString(CultureInfo.InvariantCulture),
                binding.Expires.UtcTicks.ToString(CultureInfo.InvariantCulture))
            .ToTimeLimitedDataProtector();
    }
}
