namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Validated credentials supported by the host's actual control or telemetry service.</summary>
[PublicAPI]
public enum ScimEndpointAuthentication
{
    /// <summary>The service validates the provider-generated token.</summary>
    Token,

    /// <summary>The service accepts and validates the certificate, with trusted roots supplied in or out of
    /// band.</summary>
    Certificate,

    /// <summary>The service requires both the accepted certificate and the issued token.</summary>
    Both,

    /// <summary>Authentication was explicitly arranged out of band.</summary>
    Prearranged,
}
