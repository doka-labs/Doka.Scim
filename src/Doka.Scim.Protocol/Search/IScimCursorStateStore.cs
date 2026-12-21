namespace Doka.Scim.Protocol.Search;

/// <summary>Durable tenant/source-scoped repository for protected continuation bytes.</summary>
[PublicAPI]
public interface IScimCursorStateStore
{
    /// <summary>Atomically persists a new reference through its entire advertised lifetime.</summary>
    Task SaveAsync(
        ScimProvisioningScope scope,
        string key,
        byte[] protectedState,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken
    );

    /// <summary>Retains one health proof per issuer key and scope through all advertised continuations.</summary>
    Task RetainIssuerProofAsync(
        ScimProvisioningScope scope,
        string key,
        byte[] proof,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken
    );

    /// <summary>Reads an authenticated reference. Null indicates permanently absent state.</summary>
    Task<byte[]?> ReadAsync(
        ScimProvisioningScope scope,
        string key,
        CancellationToken cancellationToken
    );
}
