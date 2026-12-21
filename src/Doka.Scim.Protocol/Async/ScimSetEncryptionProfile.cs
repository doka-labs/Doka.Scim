namespace Doka.Scim.Protocol.Async;

/// <summary>Agreed key management and authenticated content encryption on one trusted SET binding.</summary>
[PublicAPI]
public enum ScimSetEncryptionProfile
{
    /// <summary>RSA-OAEP-256 with A256CBC-HS512.</summary>
    RsaCbc,

    /// <summary>RSA-OAEP-256 with A256GCM.</summary>
    RsaGcm,

    /// <summary>Ephemeral P-256 ECDH-ES with A256KW and A256GCM.</summary>
    EcdhGcm,
}
