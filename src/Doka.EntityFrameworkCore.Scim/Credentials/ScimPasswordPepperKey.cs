namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Provides a versioned, potentially non-exportable host HMAC-SHA256 key.</summary>
[PublicAPI]
public abstract class ScimPasswordPepperKey
{
    /// <summary>Binds a stable protection context and an immutable key version supplied by the host.</summary>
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

    /// <summary>Gets the stable host-authorized protection context used in the authenticated message.</summary>
    public string ContextId { get; }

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

    /// <summary>Computes the full 32-byte MAC over the complete versioned provider message.</summary>
    public abstract void ComputeMac(
        ReadOnlySpan<byte> message,
        Span<byte> mac
    );
}
