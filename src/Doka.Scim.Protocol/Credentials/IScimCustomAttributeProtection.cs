namespace Doka.Scim.Protocol.Credentials;

/// <summary>Applies authenticated protection to schema-registered private attributes.</summary>
[PublicAPI]
public interface IScimCustomAttributeProtection
{
    /// <summary>Seals the resource-bound private attribute document.</summary>
    byte[] Protect(
        ScimCustomAttributeBinding binding,
        byte[] plaintext
    );

    /// <summary>Opens the private attribute document for the matching trusted binding.</summary>
    byte[] Unprotect(
        ScimCustomAttributeBinding binding,
        byte[] ciphertext
    );
}
