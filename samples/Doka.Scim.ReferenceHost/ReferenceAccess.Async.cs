namespace Doka.Scim.ReferenceHost;

// WHY: The host registers this authority only when Scim:SecurityEvents:AsyncRequest is set; the provider then
// accepts asynchronous writes and serves their results.
internal sealed partial class ReferenceAccess : IScimAsyncAuthority
{
    private const string AsyncIdentity = "reference-host-async";

    public Task<ScimProvisioningScope?> IdentifyAsync(
        ClaimsPrincipal caller,
        CancellationToken cancellationToken
    ) => Task.FromResult(
        FindClient(caller) is { } client
            ? new ScimProvisioningScope(client.Tenant, client.Source, client.Subject)
            : null);

    // WHY: The worker acts for the original client as the configured binding stands now; a binding that was
    // removed or moved to another inventory gets no principal, so its accepted work does not run.
    public Task<ClaimsPrincipal?> RestoreAsync(
        ScimProvisioningScope original,
        CancellationToken cancellationToken
    )
    {
        if (!_clients.TryGetValue(original.ActorId, out var client)
            || client.Tenant != original.TenantId
            || client.Source != original.SourceId)
        {
            return Task.FromResult<ClaimsPrincipal?>(null);
        }

        return Task.FromResult<ClaimsPrincipal?>(new ClaimsPrincipal(Identity(client, AsyncIdentity)));
    }

    public Task<ScimAsyncGrant?> ResolveAsync(
        ClaimsPrincipal caller,
        string resourceType,
        string method,
        string? resourceId,
        bool historicalResult,
        CancellationToken cancellationToken
    )
    {
        var client = FindClient(caller);
        var type = client?.ResourceTypes.FirstOrDefault(candidate => candidate.Name == resourceType);
        if (client is null
            || type is null
            || _events is null
            || (!historicalResult && !MayWrite(client, caller, method)))
        {
            return Task.FromResult<ScimAsyncGrant?>(null);
        }

        return Task.FromResult<ScimAsyncGrant?>(
            new ScimAsyncGrant(
                new ScimProvisioningScope(client.Tenant, client.Source, client.Subject),
                type,
                client.PolicyRevision,
                _base.AbsoluteUri,
                client.Subject,
                new SigningCredentials(_events.SigningKey, SecurityAlgorithms.EcdsaSha256)));
    }

    private Client? FindClient(
        ClaimsPrincipal caller
    ) => ReadSubject(caller) is { } subject && _clients.TryGetValue(subject, out var client)
        ? client
        : null;

    private static bool MayWrite(
        Client client,
        ClaimsPrincipal caller,
        string method
    ) => client.HasWriteScope(caller)
        && client.Operations.Contains(
            method switch
            {
                ScimHttpMethods.Post => nameof(ScimProvisioningOperation.Create),
                ScimHttpMethods.Put => nameof(ScimProvisioningOperation.Replace),
                ScimHttpMethods.Patch => nameof(ScimProvisioningOperation.Patch),
                ScimHttpMethods.Delete => nameof(ScimProvisioningOperation.Delete),
                _ => string.Empty,
            });

    /// <summary>
    ///     Returns the identity the channel of the client matches: its subject issued by the configured token issuer,
    ///     and the write scope when the binding requires one.
    /// </summary>
    private ClaimsIdentity Identity(
        Client client,
        string authenticationType
    )
    {
        var identity = new ClaimsIdentity(
            [new Claim("sub", client.Subject, ClaimValueTypes.String, _issuer)],
            authenticationType);

        if (client.WriteScope is { } scope)
        {
            identity.AddClaim(new Claim("scope", scope, ClaimValueTypes.String, _issuer));
        }

        return identity;
    }
}
