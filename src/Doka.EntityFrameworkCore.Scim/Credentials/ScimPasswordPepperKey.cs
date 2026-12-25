namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Provides a versioned, potentially non-exportable host HMAC-SHA256 key.</summary>
[PublicAPI]
public abstract class ScimPasswordPepperKey
{
    /// <summary>Binds an immutable key version to the tenant and source of each password.</summary>
    /// <param name="versionedKeyReference">The nonsecret immutable reference to the exact key version.</param>
    protected ScimPasswordPepperKey(
        string versionedKeyReference
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(versionedKeyReference);
        VersionedKeyReference = versionedKeyReference;
    }

    /// <summary>Binds an immutable key version to a context the host chose instead of the tenant and source.</summary>
    /// <remarks>
    ///     Verifiers of every source that shares the context share its key, so a compromised or lost key affects all
    ///     of them.
    /// </remarks>
    /// <param name="contextId">The stable context, for example one per tenant or per installation.</param>
    /// <param name="versionedKeyReference">The nonsecret immutable reference to the exact key version.</param>
    protected ScimPasswordPepperKey(
        string contextId,
        string versionedKeyReference
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contextId);
        ArgumentException.ThrowIfNullOrWhiteSpace(versionedKeyReference);
        ContextId = contextId;
        VersionedKeyReference = versionedKeyReference;
    }

    /// <summary>
    ///     Gets the context the host chose, or null when the key is bound to the tenant and source of each password.
    /// </summary>
    public string? ContextId { get; }

    /// <summary>Gets the nonsecret immutable reference to the exact key version.</summary>
    public string VersionedKeyReference { get; }

    /// <summary>Computes a stable default context identifier from the exact trusted tenant and source.</summary>
    public static string SourceContext(
        ScimProvisioningScope scope
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        return ScimIdentityReservation.KeyFor("Doka.Scim.PasswordPepper.Scope.v1", scope.TenantId, scope.SourceId);
    }

    /// <summary>Gets the context the authenticated message and the stored verifier name for this scope.</summary>
    internal string ContextFor(
        ScimProvisioningScope scope
    ) => ContextId ?? SourceContext(scope);

    /// <summary>Computes the full 32-byte MAC over the complete versioned provider message.</summary>
    public abstract void ComputeMac(
        ReadOnlySpan<byte> message,
        Span<byte> mac
    );
}
