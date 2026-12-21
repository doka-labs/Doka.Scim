namespace Doka.AspNetCore.Scim.Credentials;

/// <summary>Uses the configured host key ring to protect custom write-only attributes.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimCustomAttributeProtection : IScimCustomAttributeProtection
{
    private readonly IDataProtectionProvider _provider;

    /// <summary>Uses the configured host key ring to protect custom write-only attributes.</summary>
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

        return _provider.CreateProtector(
            "Doka.Scim.CustomWriteOnly.AtRest.v1",
            binding.Tenant,
            binding.Source,
            binding.ResourceId,
            binding.BaseSchema);
    }
}
