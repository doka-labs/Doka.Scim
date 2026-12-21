namespace Doka.EntityFrameworkCore.Scim;

/// <summary>
///     Resolves authenticated trust-administration authority and verified service capabilities for a proposed
///     endpoint configuration.
/// </summary>
[PublicAPI]
public interface IScimEndpointEnrollmentAuthority
{
    /// <summary>
    ///     Checks issuer, service assignment, allowed subject and role for this actor before returning a scoped
    ///     enrollment agreement.
    /// </summary>
    ScimEndpointEnrollment? Resolve(
        ScimProvisioningScope scope,
        string resourceId,
        string applicationType,
        string? subjectName
    );
}
