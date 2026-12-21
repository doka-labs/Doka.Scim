namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Checks a scoped, sealed EndpointApp token without disclosing it through SCIM GET or returning
/// plaintext.</summary>
[PublicAPI]
public sealed class EfScimEndpointCredentials<TContext> : IScimEndpointCredentials
    where TContext : DbContext
{
    private readonly TimeProvider? _clock;
    private readonly ScimDeviceCredentialStore _credentials;
    private readonly TContext _db;
    private readonly IScimEndpointExternalAuthenticator? _external;

    /// <summary>Checks a scoped, sealed EndpointApp token without disclosing it through SCIM GET or returning
    /// plaintext.</summary>
    public EfScimEndpointCredentials(
        TContext db,
        ScimDeviceCredentialStore credentials,
        IScimEndpointExternalAuthenticator? external = null,
        TimeProvider? clock = null
    )
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(credentials);
        _db = db;
        _credentials = credentials;
        _external = external;
        _clock = clock;
    }

    /// <inheritdoc />
    public Task<bool> VerifyTokenAsync(
        ScimEndpointBindingId binding,
        ScimEndpointPeer peer,
        ReadOnlyMemory<byte> token,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(peer);

        return Live(binding, peer) && token.Length is > 0 and <= 2000 && peer.MatchesToken(token.Span)
            ? _credentials.CheckEndpointTokenAsync(_db, binding, peer, token, cancellationToken)
            : Task.FromResult(false);
    }

    /// <inheritdoc />
    public Task<DateTimeOffset?> VerifyExternalAsync(
        ScimEndpointBindingId binding,
        ScimEndpointPeer peer,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(peer);

        return Live(binding, peer) && _external is not null
            ? _external.VerifyAsync(binding, peer, cancellationToken)
            : Task.FromResult<DateTimeOffset?>(null);
    }

    private bool Live(
        ScimEndpointBindingId binding,
        ScimEndpointPeer peer
    ) => peer.IsActive
        && peer.ValidUntil > (_clock ?? TimeProvider.System).GetUtcNow()
        && peer.AttestedTenant == binding.Tenant
        && peer.AttestedService == binding.Service;
}
