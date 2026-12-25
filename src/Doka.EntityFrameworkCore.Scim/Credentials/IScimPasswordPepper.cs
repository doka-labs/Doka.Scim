namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Resolves the host's current versioned, purpose-bound HMAC-SHA256 context when a pepper is
/// configured.</summary>
[PublicAPI]
public interface IScimPasswordPepper
{
    /// <summary>Resolves the trusted operational key for a new assignment, or throws on a binding failure.</summary>
    ScimPasswordPepperKey Resolve(
        ScimProvisioningScope scope
    );

    /// <summary>Resolves exactly the recorded context and version. Hosts supporting rotation can resolve historic
    /// references here.</summary>
    ScimPasswordPepperKey ResolveVersion(
        ScimProvisioningScope scope,
        string contextId,
        string versionedKeyReference
    )
    {
        var key = Resolve(scope);
        if (key.ContextFor(scope) != contextId
            || key.VersionedKeyReference != versionedKeyReference)
        {
            throw new InvalidOperationException("The recorded pepper key is unavailable.");
        }

        return key;
    }
}
