namespace Doka.AspNetCore.Scim.Credentials;

/// <summary>Uses the configured host key ring to protect custom write-only attributes.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimCustomAttributeProtection : IScimCustomAttributeProtection
{
    private readonly IDataProtectionProvider _provider;

    /// <summary>Creates the protection on the key ring of the host.</summary>
    /// <param name="provider">
    ///     The key ring that seals the values. Every host that reads them needs the same persisted ring.
    /// </param>
    public ScimCustomAttributeProtection(
        IDataProtectionProvider provider
    )
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    /// <inheritdoc />
    public byte[] Protect(
        ScimCustomAttributeBinding binding,
        byte[] plaintext
    )
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        return GetProtector(binding)
            .Protect(plaintext);
    }

    /// <inheritdoc />
    public byte[] Unprotect(
        ScimCustomAttributeBinding binding,
        byte[] ciphertext
    )
    {
        ArgumentNullException.ThrowIfNull(ciphertext);

        return GetProtector(binding)
            .Unprotect(ciphertext);
    }

    private IDataProtector GetProtector(
        ScimCustomAttributeBinding binding
    )
    {
        ArgumentNullException.ThrowIfNull(binding);

        return _provider.CreateRetainedProtector(
            "Doka.Scim.CustomWriteOnly.AtRest.v1",
            binding.Tenant,
            binding.Source,
            binding.ResourceId,
            binding.BaseSchema);
    }
}
