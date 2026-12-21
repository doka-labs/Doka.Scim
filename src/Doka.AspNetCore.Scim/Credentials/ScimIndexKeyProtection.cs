namespace Doka.AspNetCore.Scim.Credentials;

internal sealed class ScimIndexKeyProtection : IScimIndexKeyProtection
{
    private readonly IDataProtectionProvider _provider;

    public ScimIndexKeyProtection(
        IDataProtectionProvider provider
    )
    {
        _provider = provider;
    }

    public byte[] Protect(
        ScimIndexKeyBinding binding,
        byte[] operationalKey
    )
    {
        ArgumentNullException.ThrowIfNull(operationalKey);
        ArgumentOutOfRangeException.ThrowIfZero(operationalKey.Length);

        return Protector(binding)
            .Protect(operationalKey);
    }

    public byte[] Unprotect(
        ScimIndexKeyBinding binding,
        byte[] envelope
    )
    {
        ArgumentNullException.ThrowIfNull(envelope);

        return Protector(binding)
            .Unprotect(envelope);
    }

    private IDataProtector Protector(
        ScimIndexKeyBinding binding
    )
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentException.ThrowIfNullOrWhiteSpace(binding.Installation);
        ArgumentException.ThrowIfNullOrWhiteSpace(binding.Tenant);
        ArgumentException.ThrowIfNullOrWhiteSpace(binding.Source);
        ArgumentException.ThrowIfNullOrWhiteSpace(binding.Index);
        ArgumentException.ThrowIfNullOrWhiteSpace(binding.ConstructionVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(binding.KeyPurpose);
        ArgumentException.ThrowIfNullOrWhiteSpace(binding.KeyId);
        if (_provider is EphemeralDataProtectionProvider)
        {
            throw new InvalidOperationException("Operational index keys require a retained host protection provider.");
        }

        return _provider.CreateProtector(
            "Doka.Scim.OperationalIndexKey.v1",
            binding.Installation,
            binding.Tenant,
            binding.Source,
            binding.Index,
            binding.ConstructionVersion,
            binding.KeyPurpose,
            binding.KeyId);
    }
}
