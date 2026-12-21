namespace Doka.Scim.Protocol.Search;

/// <summary>Installation-shared cursor invalidation for one trusted actor in a tenant and source.</summary>
[PublicAPI]
public interface IScimCursorAuthorization
{
    /// <summary>
    ///     Invalidates all prior cursors for this actor. Call from the trusted host when rights change outside the
    ///     query path.
    /// </summary>
    Task InvalidateAsync(
        ScimProvisioningScope scope,
        CancellationToken cancellationToken
    );

    /// <summary>Observes the current nonsecret host revision and selects a durable audience epoch.</summary>
    Task<ScimCursorAuthorizationStamp> ObserveAsync(
        ScimProvisioningScope scope,
        string audience,
        string revision,
        Func<string, bool> mayContinuePrior,
        CancellationToken cancellationToken
    );

    /// <summary>
    ///     Checks that neither the global actor fence nor the selected audience fence changed during the read.
    /// </summary>
    Task<bool> IsCurrentAsync(
        ScimProvisioningScope scope,
        string audience,
        ScimCursorAuthorizationStamp expected,
        CancellationToken cancellationToken
    );
}
