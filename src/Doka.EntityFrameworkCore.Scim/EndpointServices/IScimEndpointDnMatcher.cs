namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Optional qualified matching rules for a full RFC 4514 distinguished name.</summary>
[PublicAPI]
public interface IScimEndpointDnMatcher
{
    /// <summary>Validates equality between the configured complete name and the complete signed subject.</summary>
    bool Matches(
        string configuredName,
        X500DistinguishedName signedSubject
    );
}
