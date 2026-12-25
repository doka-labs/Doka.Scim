namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Applies scoped provisioning policy without treating an enrollment as a successful peer
/// authentication.</summary>
[PublicAPI]
public sealed class ScimEndpointEnrollmentPolicy : IScimEndpointAuthenticationPolicy
{
    private readonly IScimEndpointEnrollmentAuthority _authority;

    /// <summary>Uses the authority that decides each enrollment; without its agreement no enrollment is
    /// accepted.</summary>
    public ScimEndpointEnrollmentPolicy(
        IScimEndpointEnrollmentAuthority authority
    )
    {
        ArgumentNullException.ThrowIfNull(authority);
        _authority = authority;
    }

    /// <inheritdoc />
    public ScimEndpointAuthentication ChooseAuthentication(
        ScimProvisioningScope scope,
        string resourceId,
        string applicationType,
        JsonElement certificateInfo
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(resourceId);
        ArgumentNullException.ThrowIfNull(applicationType);
        var hasCert = certificateInfo.ValueKind == JsonValueKind.Object;
        var subject = hasCert
            ? ReadSubject(certificateInfo)
            : null;

        var agreement = _authority.Resolve(scope, resourceId, applicationType, subject);
        if (agreement is null
            || agreement.Tenant != scope.TenantId
            || agreement.Source != scope.SourceId
            || agreement.EndpointApp != resourceId
            || !string.Equals(agreement.ApplicationType, applicationType, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrEmpty(agreement.Service)
            || string.IsNullOrEmpty(agreement.PolicyRevision))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.Forbidden,
                null,
                "The endpoint credential enrollment is unauthorized.");
        }

        if (!hasCert)
        {
            if (agreement.Dual)
            {
                throw Unqualified();
            }

            return agreement.ExternalWithoutCertificate
                ? ScimEndpointAuthentication.Prearranged
                : ScimEndpointAuthentication.Token;
        }

        if (certificateInfo.TryGetProperty(ScimAttributeNames.RootCa, out var root)
            && root.ValueKind != JsonValueKind.Null)
        {
            if (root.ValueKind != JsonValueKind.String
                || !root.TryGetBytesFromBase64(out var bytes))
            {
                throw Unqualified();
            }

            try
            {
                using var anchor = X509CertificateLoader.LoadCertificate(bytes);
                var sha = anchor.GetCertHashString(HashAlgorithmName.SHA256);
                if (!anchor.RawDataMemory.Span.SequenceEqual(bytes)
                    || !agreement.AuthorizedAnchorSha256.Contains(sha, StringComparer.OrdinalIgnoreCase))
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.Forbidden,
                        null,
                        "The supplied trust anchor is unauthorized for this endpoint service.");
                }
            }
            catch (CryptographicException)
            {
                throw Unqualified();
            }
        }
        else if (!agreement.HasOutOfBandAnchors)
        {
            throw Unqualified();
        }

        return agreement.Dual
            ? ScimEndpointAuthentication.Both
            : ScimEndpointAuthentication.Certificate;
    }

    /// <summary>Returns the submitted subject name, or null when the client left the optional name out.</summary>
    private static string? ReadSubject(
        JsonElement certificateInfo
    )
    {
        if (!certificateInfo.TryGetProperty(ScimAttributeNames.SubjectName, out var name)
            || name.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return name.ValueKind == JsonValueKind.String
            && name.GetString() is { } subject
            && ScimCertificateSubjectName.IsValid(subject)
                ? subject
                : throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "The endpoint certificate subject is invalid.");
    }

    private static ScimProtocolException Unqualified() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "The endpoint service has no qualified credential configuration for this mode.");
}
