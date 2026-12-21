namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Reverse-lookup authority used only for the certificate SAN dNSName branch.</summary>
[PublicAPI]
public interface IScimEndpointReverseDns
{
    /// <summary>Returns positive or negative evidence and original expiry for this exact peer and authorization
    /// probe.</summary>
    Task<ScimPtrEvidence?> ResolveAsync(
        Guid probe,
        IPAddress peer,
        ScimEndpointBindingId binding,
        string policyRevision,
        CancellationToken cancellationToken
    );
}
