namespace Doka.Scim.Protocol.Credentials;

/// <summary>Seals and authenticates an authoritative device credential for exactly one resource field.</summary>
[PublicAPI]
public interface IScimDeviceCredentialProtection
{
    /// <summary>Protects the complete scalar's UTF-8 JSON representation.</summary>
    byte[] Protect(
        ScimDeviceCredentialBinding binding,
        byte[] plaintext
    );

    /// <summary>Opens a ciphertext only for its intended resource and field.</summary>
    byte[] Unprotect(
        ScimDeviceCredentialBinding binding,
        byte[] ciphertext
    );
}
