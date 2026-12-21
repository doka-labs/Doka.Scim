namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Validates service enrollment and the trusted control or telemetry service's actual authentication
///     prerequisites.
/// </summary>
[PublicAPI]
public interface IScimEndpointAuthenticationPolicy
{
    /// <summary>Selects a qualified mode using trusted service configuration and the candidate application
    /// data.</summary>
    ScimEndpointAuthentication ChooseAuthentication(
        ScimProvisioningScope scope,
        string resourceId,
        string applicationType,
        JsonElement certificateInfo
    );
}
