namespace Doka.Scim.Protocol.Credentials;

/// <summary>
///     Protects temporary owner-transfer payloads under their independent delivery purpose and original deadline.
/// </summary>
[PublicAPI]
public interface IScimFdoTransferProtection
{
    /// <summary>Returns a recipient-bound envelope under the immutable absolute expiry.</summary>
    byte[] Protect(
        ScimFdoTransferBinding binding,
        byte[] pem
    );

    /// <summary>Opens a verified envelope for the same recipient and original unexpired operation.</summary>
    byte[] Unprotect(
        ScimFdoTransferBinding binding,
        byte[] envelope
    );
}
