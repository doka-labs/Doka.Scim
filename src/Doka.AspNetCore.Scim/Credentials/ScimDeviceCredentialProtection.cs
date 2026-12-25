namespace Doka.AspNetCore.Scim.Credentials;

/// <summary>Uses the host key ring to protect authoritative device credentials at rest.</summary>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class ScimDeviceCredentialProtection : IScimDeviceCredentialProtection
{
    private readonly IDataProtectionProvider _provider;

    /// <summary>Creates the protection on the key ring of the host.</summary>
    /// <param name="provider">
    ///     The key ring that seals the credentials. A credential whose key is lost cannot be read again.
    /// </param>
    public ScimDeviceCredentialProtection(
        IDataProtectionProvider provider
    )
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    /// <inheritdoc />
    public byte[] Protect(
        ScimDeviceCredentialBinding binding,
        byte[] plaintext
    )
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        return Protector(binding)
            .Protect(plaintext);
    }

    /// <inheritdoc />
    public byte[] Unprotect(
        ScimDeviceCredentialBinding binding,
        byte[] ciphertext
    )
    {
        ArgumentNullException.ThrowIfNull(ciphertext);

        return Protector(binding)
            .Unprotect(ciphertext);
    }

    private IDataProtector Protector(
        ScimDeviceCredentialBinding binding
    )
    {
        ArgumentNullException.ThrowIfNull(binding);

        return _provider.CreateRetainedProtector(
            "Doka.Scim.DeviceCredential.AtRest.v1",
            binding.TenantId,
            binding.SourceId,
            binding.ResourceId,
            binding.SchemaId,
            binding.Attribute);
    }
}
