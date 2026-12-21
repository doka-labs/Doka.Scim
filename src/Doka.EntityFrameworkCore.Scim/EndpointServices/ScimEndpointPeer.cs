namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Actual peer and possession evidence obtained on a service connection or from a qualified TLS
/// terminator.</summary>
[PublicAPI]
public sealed class ScimEndpointPeer : IDisposable
{
    private readonly byte[] _tokenDigest;
    private int _disposed;

    private ScimEndpointPeer(
        Guid connection,
        IPAddress address,
        X509Certificate2? leaf,
        DateTimeOffset until,
        ReadOnlySpan<byte> tokenDigest
    )
    {
        Connection = connection;
        Address = address;
        Certificate = leaf is null
            ? null
            : X509CertificateLoader.LoadCertificate(leaf.RawData);

        ValidUntil = until;

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        _tokenDigest = tokenDigest.ToArray();
    }

    private SslStream? Stream { get; init; }

    /// <summary>Unpredictable identifier for this validated physical or delegated connection.</summary>
    public Guid Connection { get; }

    /// <summary>Observed peer supplied by the owning transport.</summary>
    public IPAddress Address { get; }

    /// <summary>Public leaf for which peer key possession was demonstrated by the negotiated transport.</summary>
    public X509Certificate2? Certificate { get; }

    /// <summary>Latest time at which this evidence may still be used by the owning connection.</summary>
    public DateTimeOffset ValidUntil { get; }

    internal string? AttestedTenant { get; private init; }
    internal string? AttestedService { get; private init; }

    internal bool IsActive => Volatile.Read(ref _disposed) == 0
        && (Stream is null || (Stream.CanRead && Stream.IsAuthenticated));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(_tokenDigest);
        Certificate?.Dispose();
    }

    /// <summary>Captures facts after authenticating the server's actual TLS stream. The address must come from its
    /// connected socket.</summary>
    public static ScimEndpointPeer FromTls(
        ScimEndpointAccess access,
        SslStream stream,
        IPEndPoint remoteEndpoint,
        ReadOnlySpan<byte> applicationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(remoteEndpoint);
        if (!stream.IsServer
            || !stream.IsAuthenticated
            || !stream.IsEncrypted
            || !stream.IsSigned)
        {
            throw new InvalidOperationException("The service TLS handshake is incomplete.");
        }

        using var leaf = stream is { IsMutuallyAuthenticated: true, RemoteCertificate: { } certificate }
            ? X509CertificateLoader.LoadCertificate(certificate.GetRawCertData())
            : null;

        return new ScimEndpointPeer(
            Guid.NewGuid(),
            remoteEndpoint.Address,
            leaf,
            DateTimeOffset.MaxValue,
            applicationToken.IsEmpty
                ? []
                : SHA256.HashData(applicationToken))
        {
            AttestedTenant = access.Tenant,
            AttestedService = access.Service,
            Stream = stream,
        };
    }

    internal bool MatchesToken(
        ReadOnlySpan<byte> token
    )
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(token, digest);

        return CryptographicOperations.FixedTimeEquals(digest, _tokenDigest);
    }

    /// <summary>Obtains qualified peer evidence from the configured terminator, bound to this live receiving request,
    /// service and tenant.</summary>
    public static async Task<ScimEndpointPeer?> FromTerminatorAsync(
        ScimEndpointAccess access,
        Guid receivingRequest,
        IScimEndpointTerminator terminator,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(terminator);
        var evidence = await terminator
            .VerifyAsync(access, receivingRequest, cancellationToken)
            .ConfigureAwait(false);

        if (receivingRequest == Guid.Empty
            || evidence is null
            || evidence.ReceivingRequest != receivingRequest
            || evidence.Connection == Guid.Empty
            || evidence.Tenant != access.Tenant
            || evidence.Service != access.Service)
        {
            return null;
        }

        return new ScimEndpointPeer(
            evidence.Connection,
            evidence.Address,
            evidence.ProvenLeaf,
            evidence.ValidUntil,
            evidence.TokenDigest.Span)
        {
            AttestedTenant = access.Tenant,
            AttestedService = access.Service,
        };
    }
}
