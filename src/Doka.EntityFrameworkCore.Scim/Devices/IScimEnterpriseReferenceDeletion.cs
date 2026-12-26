namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Trusted host configuration and separate authorization for effective Device corrections.</summary>
[PublicAPI]
public interface IScimEnterpriseReferenceDeletion
{
    /// <summary>Chooses the disposition for this exact scoped EndpointApp.</summary>
    ScimEnterpriseReferenceDisposition GetDisposition(
        ScimProvisioningScope scope,
        string endpointApplicationId
    );

    /// <summary>
    ///     Returns a separately authorized Device write scope, or null if cleanup is denied. A scope without a service
    ///     base takes the one of the requester.
    /// </summary>
    ScimProvisioningScope? AuthorizeCleanup(
        ScimProvisioningScope requester,
        string endpointApplicationId,
        string deviceId
    );
}
