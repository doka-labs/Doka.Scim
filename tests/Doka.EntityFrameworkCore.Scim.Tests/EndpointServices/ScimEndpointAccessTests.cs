using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Doka.EntityFrameworkCore.Scim.Tests.EndpointServices;

public sealed partial class ScimEndpointAccessTests
{
    public enum CertificateDenial
    {
        ForeignTrustAnchor,
        ServerPurposeCertificate,
        MissingCertificate,
        OtherName,
        ExpiredLeaf,
        LeafNotYetValid,
    }

    public enum PtrDenial
    {
        ExpiredTemporaryFailureWithoutStaleness,
        TemporaryFailureBeyondMaximumStaleness,
        StaleNoData,
        StaleNameError,
        TemporaryFailureWithZeroTtl,
        InvalidOrigin,
        OtherAddress,
        FreshNameError,
        FreshNoData,
        FreshIndeterminate,
        ZeroTtlFromBeforeTheCheck,
        OtherProbe,
        OtherBinding,
        EarlierPolicy,
    }

    public enum TlsDenial
    {
        OtherToken,
        OtherPtrName,
        CredentialOfOtherSource,
        RevokedCertificate,
        NativeRevocationStatus,
        ChangedPolicy,
    }

    private static ScimEndpointAccess Access => new("company", "telemetry-service", "telemetry", "device-1", "read");

    private static ScimEndpointBindingId Id => new(
        "company",
        "inventory",
        "telemetry-service",
        "telemetry",
        "app-1",
        3,
        "credentials-2");

    private static DateTimeOffset Now { get; } = new(
        2026,
        1,
        2,
        3,
        4,
        5,
        TimeSpan.Zero);

    // WHY: TLS judges the certificates against the system clock, so their windows span every run while the access
    // decisions use the fixed clock.
    private static DateTimeOffset CertificatesFrom { get; } = new(
        2000,
        1,
        1,
        0,
        0,
        0,
        TimeSpan.Zero);

    private static DateTimeOffset CertificatesUntil { get; } = new(
        2099,
        12,
        31,
        0,
        0,
        0,
        TimeSpan.Zero);

    [Fact]
    public async Task TryUseAsync_RealMutualTlsWithBoundLeafPtrAndToken_AdmitsOneFencedUse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        await using var tls = await TlsPeer.ConnectAsync(keys, cancellationToken);
        var host = new Host(keys);

        // Act
        var admitted = await host.UseAsync(tls.Peer, "valid", cancellationToken);

        // Assert
        Assert.True(admitted);
        Assert.Equal(1, host.Uses);
    }

    [Theory]
    [InlineData(TlsDenial.OtherToken)]
    [InlineData(TlsDenial.OtherPtrName)]
    [InlineData(TlsDenial.CredentialOfOtherSource)]
    [InlineData(TlsDenial.RevokedCertificate)]
    [InlineData(TlsDenial.NativeRevocationStatus)]
    [InlineData(TlsDenial.ChangedPolicy)]
    public async Task TryUseAsync_RealMutualTlsWithOneUnmetCondition_DeniesWithoutUse(
        TlsDenial denial
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        await using var tls = await TlsPeer.ConnectAsync(keys, cancellationToken);
        var host = TlsDenialHost(keys, denial);
        var token = denial == TlsDenial.OtherToken
            ? "other"
            : "valid";

        // Act
        var admitted = await host.UseAsync(tls.Peer, token, cancellationToken);

        // Assert
        Assert.False(admitted);
        Assert.Equal(0, host.Uses);
    }

    [Theory]
    [InlineData(CertificateDenial.ForeignTrustAnchor)]
    [InlineData(CertificateDenial.ServerPurposeCertificate)]
    [InlineData(CertificateDenial.MissingCertificate)]
    [InlineData(CertificateDenial.OtherName)]
    [InlineData(CertificateDenial.ExpiredLeaf)]
    [InlineData(CertificateDenial.LeafNotYetValid)]
    public async Task TryUseAsync_CertificateModeWithUnacceptableCertificate_DeniesWithoutUse(
        CertificateDenial denial
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = denial switch
        {
            CertificateDenial.ExpiredLeaf => new Keys(leafUntil: Now.AddMinutes(-1)),
            CertificateDenial.LeafNotYetValid => new Keys(leafFrom: Now.AddMinutes(1)),
            _ => new Keys(),
        };

        using var foreign = new Keys();
        var presented = denial switch
        {
            CertificateDenial.ServerPurposeCertificate => keys.Server,
            CertificateDenial.MissingCertificate => null,
            _ => keys.Leaf,
        };

        using var peer = await Host.ProxyAsync(presented, cancellationToken);
        var host = new Host(keys)
        {
            Mode = ScimEndpointAuthentication.Certificate,
            TrustOverride = denial == CertificateDenial.ForeignTrustAnchor
                ? foreign.Root
                : null,
        };

        if (denial == CertificateDenial.OtherName)
        {
            host.Name = "Client";
        }

        // Act
        var admitted = await host.UseAsync(peer, "", cancellationToken);

        // Assert
        Assert.False(admitted);
        Assert.Equal(0, host.Uses);
    }

    [Fact]
    public async Task TryUseAsync_PeerClosedBeforeAdmission_DeniesWithoutAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        using var peer = await Host.ProxyAsync(null, cancellationToken);
        var admissions = 0;
        var installed = new ScimInstalledEndpointAccess((_, _) => admissions++, new Clock(peer.Dispose));
        installed.Install(Access, [new ScimEndpointGrant(Id, ScimEndpointAuthentication.Token, null, ["read"])]);
        var evaluator = new ScimEndpointAccessEvaluator(installed, new Host(keys), clock: new Clock());

        // Act
        var admitted = await evaluator.TryUseAsync(Access, peer, "valid"u8.ToArray(), cancellationToken);

        // Assert
        Assert.False(admitted);
        Assert.Equal(0, admissions);
    }

    // WHY: A reinstall while the token is verified and the following retry form one retry scenario; the contract is
    // that the decision taken before the reinstall is rejected while the retry against the current install succeeds.
    [Fact]
    public async Task TryUseAsync_ReinstallDuringAuthenticationThenRetry_RejectsPriorDecisionAndAdmitsRetry()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);
        var host = new Host(keys);
        var count = 0;
        var policy = new ScimInstalledEndpointAccess((_, _) => count++, new Clock());
        var grant = new ScimEndpointGrant(Id, ScimEndpointAuthentication.Token, null, ["read"]);
        policy.Install(Access, [grant]);
        host.DuringTokenVerification = () => policy.Install(Access, [grant]);
        var verifier = new ScimEndpointAccessEvaluator(policy, host, clock: new Clock());

        // Act
        var first = await verifier.TryUseAsync(Access, peer, "valid"u8.ToArray(), cancellationToken);
        var admissionsAfterFirst = count;
        host.DuringTokenVerification = null;
        var retry = await verifier.TryUseAsync(Access, peer, "valid"u8.ToArray(), cancellationToken);

        // Assert
        Assert.False(first);
        Assert.Equal(0, admissionsAfterFirst);
        Assert.True(retry);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task TryUseAsync_FullDistinguishedNameMatch_AdmitsWithoutReverseDnsLookup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = DistinguishedNameHost(keys);
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "valid", cancellationToken);

        // Assert
        Assert.True(admitted);
        Assert.Equal(0, host.Lookups);
    }

    [Fact]
    public async Task TryUseAsync_PartialDistinguishedName_Denies()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = DistinguishedNameHost(keys);
        host.Name = "CN=Client";
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "valid", cancellationToken);

        // Assert
        Assert.False(admitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryUseAsync_SecondGrantWithoutTokenForSecondMember_Denies(
        bool aggregate
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = DistinguishedNameHost(keys);
        host.Second = Id with { EndpointApp = "app-2" };
        host.Aggregate = aggregate;
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "valid", cancellationToken);

        // Assert
        Assert.False(admitted);
    }

    [Fact]
    public async Task TryUseAsync_AggregationWithCurrentGrantsForEveryMember_Admits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = DistinguishedNameHost(keys);
        host.Second = Id with { EndpointApp = "app-2" };
        host.Aggregate = true;
        host.GrantSecondToken = true;
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "valid", cancellationToken);

        // Assert
        Assert.True(admitted);
    }

    [Fact]
    public async Task TryUseAsync_TwoMatchingBindingsWithoutAggregation_Denies()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = DistinguishedNameHost(keys);
        host.Second = Id with { EndpointApp = "app-2" };
        host.GrantSecondToken = true;
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "valid", cancellationToken);

        // Assert
        Assert.False(admitted);
    }

    [Fact]
    public async Task TryUseAsync_AggregationMemberOfOtherTenant_Denies()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = DistinguishedNameHost(keys);
        host.Second = Id with { Tenant = "other" };
        host.Aggregate = true;
        host.GrantSecondToken = true;
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "valid", cancellationToken);

        // Assert
        Assert.False(admitted);
    }

    [Fact]
    public async Task TryUseAsync_PrearrangedModeWithoutExternalVerification_Denies()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = PrearrangedHost(keys, false);
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "", cancellationToken);

        // Assert
        Assert.False(admitted);
    }

    [Fact]
    public async Task TryUseAsync_PrearrangedModeWithExternalVerification_Admits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = PrearrangedHost(keys, true);
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "", cancellationToken);

        // Assert
        Assert.True(admitted);
    }

    [Theory]
    [InlineData("other", "read")]
    [InlineData("telemetry-service", "control")]
    public async Task TryUseAsync_PrearrangedAccessForUngrantedServiceOrPermission_Denies(
        string service,
        string permission
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = PrearrangedHost(keys, true);
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);
        var access = Access with
        {
            Service = service,
            Permission = permission,
        };

        // Act
        var admitted = await host.UseAsync(peer, "", access, cancellationToken);

        // Assert
        Assert.False(admitted);
    }

    [Fact]
    public async Task TryUseAsync_FreshTemporaryPtrFailure_AdmitsAndObservesFreshUse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = new Host(keys)
        {
            Mode = ScimEndpointAuthentication.Certificate,
            Result = ScimPtrResult.TemporaryFailure,
        };

        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "", cancellationToken);

        // Assert
        Assert.True(admitted);
        Assert.Equal((ScimPtrResult.TemporaryFailure, ScimPtrUse.Fresh), host.Observation);
    }

    [Fact]
    public async Task TryUseAsync_ExpiredTemporaryPtrFailureWithinMaximumStaleness_AdmitsAndObservesServeStale()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = StalePtrHost(keys, ScimPtrResult.TemporaryFailure, TimeSpan.FromMinutes(3));
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "", cancellationToken);

        // Assert
        Assert.True(admitted);
        Assert.Equal((ScimPtrResult.TemporaryFailure, ScimPtrUse.ServeStale), host.Observation);
    }

    [Fact]
    public async Task TryUseAsync_ExpiredTemporaryPtrFailureWithoutMaximumStaleness_DeniesAndObservesDenial()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = StalePtrHost(keys, ScimPtrResult.TemporaryFailure, null);
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "", cancellationToken);

        // Assert
        Assert.False(admitted);
        Assert.Equal((ScimPtrResult.TemporaryFailure, ScimPtrUse.Denied), host.Observation);
    }

    [Fact]
    public async Task TryUseAsync_StaleNoDataWithinMaximumStaleness_DeniesAndObservesDenial()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = StalePtrHost(keys, ScimPtrResult.NoData, TimeSpan.FromHours(5));
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "", cancellationToken);

        // Assert
        Assert.False(admitted);
        Assert.Equal((ScimPtrResult.NoData, ScimPtrUse.Denied), host.Observation);
    }

    [Fact]
    public async Task TryUseAsync_PositivePtrWithZeroTtl_AdmitsAndObservesCurrentProbeOnly()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = ZeroTtlPtrHost(keys, ScimPtrResult.Positive);
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "", cancellationToken);

        // Assert
        Assert.True(admitted);
        Assert.Equal((ScimPtrResult.Positive, ScimPtrUse.CurrentProbeOnly), host.Observation);
    }

    [Theory]
    [InlineData(PtrDenial.ExpiredTemporaryFailureWithoutStaleness)]
    [InlineData(PtrDenial.TemporaryFailureBeyondMaximumStaleness)]
    [InlineData(PtrDenial.StaleNoData)]
    [InlineData(PtrDenial.StaleNameError)]
    [InlineData(PtrDenial.TemporaryFailureWithZeroTtl)]
    [InlineData(PtrDenial.InvalidOrigin)]
    [InlineData(PtrDenial.OtherAddress)]
    [InlineData(PtrDenial.FreshNameError)]
    [InlineData(PtrDenial.FreshNoData)]
    [InlineData(PtrDenial.FreshIndeterminate)]
    [InlineData(PtrDenial.ZeroTtlFromBeforeTheCheck)]
    [InlineData(PtrDenial.OtherProbe)]
    [InlineData(PtrDenial.OtherBinding)]
    [InlineData(PtrDenial.EarlierPolicy)]
    public async Task TryUseAsync_UnusableReverseDnsEvidence_Denies(
        PtrDenial denial
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var keys = new Keys();
        var host = PtrDenialHost(keys, denial);
        using var peer = await Host.ProxyAsync(keys.Leaf, cancellationToken);

        // Act
        var admitted = await host.UseAsync(peer, "", cancellationToken);

        // Assert
        Assert.False(admitted);
    }

    private static Host TlsDenialHost(
        Keys keys,
        TlsDenial denial
    )
    {
        var host = new Host(keys);
        switch (denial)
        {
            case TlsDenial.OtherToken:
                break;
            case TlsDenial.OtherPtrName:
                host.PtrName = "other.example";
                break;
            case TlsDenial.CredentialOfOtherSource:
                host.PtrName = "peer.example.";
                host.Credential = Id with { Source = "other" };
                break;
            case TlsDenial.RevokedCertificate:
                host.Revoked = true;
                break;
            case TlsDenial.NativeRevocationStatus:
                host.NativeStatus = true;
                break;
            case TlsDenial.ChangedPolicy:
                host.PolicyChanged = true;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(denial));
        }

        return host;
    }

    private static Host DistinguishedNameHost(
        Keys keys
    ) => new(keys)
    {
        Name = "CN=Client,O=Operator",
        PtrName = "wrong.example",
    };

    private static Host PrearrangedHost(
        Keys keys,
        bool external
    ) => new(keys)
    {
        Name = "CN=Client,O=Operator",
        PtrName = "wrong.example",
        Mode = ScimEndpointAuthentication.Prearranged,
        External = external,
    };

    private static Host StalePtrHost(
        Keys keys,
        ScimPtrResult result,
        TimeSpan? maxStale
    ) => new(keys)
    {
        Mode = ScimEndpointAuthentication.Certificate,
        Result = result,
        Obtained = Now.AddMinutes(-20),
        Expires = Now.AddMinutes(-2),
        MaxStale = maxStale,
    };

    /// <summary>Returns a host whose cached answer is unexpired and still carries the matching name.</summary>
    private static Host FreshPtrHost(
        Keys keys,
        ScimPtrResult result
    ) => new(keys)
    {
        Mode = ScimEndpointAuthentication.Certificate,
        Result = result,
    };

    private static Host ZeroTtlPtrHost(
        Keys keys,
        ScimPtrResult result,
        DateTimeOffset? obtained = null
    ) => new(keys)
    {
        Mode = ScimEndpointAuthentication.Certificate,
        Result = result,
        Obtained = obtained ?? Now,
        Expires = obtained ?? Now,
        MaxStale = TimeSpan.FromHours(5),
    };

    private static Host PtrDenialHost(
        Keys keys,
        PtrDenial denial
    )
    {
        var host = denial switch
        {
            PtrDenial.ExpiredTemporaryFailureWithoutStaleness => StalePtrHost(
                keys,
                ScimPtrResult.TemporaryFailure,
                null),
            PtrDenial.TemporaryFailureBeyondMaximumStaleness => StalePtrHost(
                keys,
                ScimPtrResult.TemporaryFailure,
                TimeSpan.FromMinutes(2)),
            PtrDenial.StaleNoData => StalePtrHost(keys, ScimPtrResult.NoData, TimeSpan.FromHours(5)),
            PtrDenial.StaleNameError => StalePtrHost(keys, ScimPtrResult.NameError, TimeSpan.FromHours(5)),
            PtrDenial.TemporaryFailureWithZeroTtl => ZeroTtlPtrHost(keys, ScimPtrResult.TemporaryFailure),
            PtrDenial.InvalidOrigin or PtrDenial.OtherAddress => ZeroTtlPtrHost(keys, ScimPtrResult.Positive),
            PtrDenial.FreshNameError => FreshPtrHost(keys, ScimPtrResult.NameError),
            PtrDenial.FreshNoData => FreshPtrHost(keys, ScimPtrResult.NoData),
            PtrDenial.FreshIndeterminate => FreshPtrHost(keys, ScimPtrResult.Indeterminate),
            PtrDenial.ZeroTtlFromBeforeTheCheck => ZeroTtlPtrHost(keys, ScimPtrResult.Positive, Now.AddTicks(-1)),
            PtrDenial.OtherProbe or PtrDenial.OtherBinding or PtrDenial.EarlierPolicy => FreshPtrHost(
                keys,
                ScimPtrResult.Positive),
            _ => throw new ArgumentOutOfRangeException(nameof(denial)),
        };

        host.ValidOrigin = denial != PtrDenial.InvalidOrigin;
        host.Address = denial == PtrDenial.OtherAddress
            ? IPAddress.Loopback
            : null;

        host.AlterEvidence = denial switch
        {
            PtrDenial.OtherProbe => evidence => evidence with { Probe = Guid.NewGuid() },
            PtrDenial.OtherBinding => evidence => evidence with { Binding = Id with { EndpointApp = "app-2" } },
            PtrDenial.EarlierPolicy => evidence => evidence with { PolicyRevision = "policy-0" },
            _ => null,
        };

        return host;
    }

    private sealed class TlsPeer : IAsyncDisposable
    {
        private readonly TcpClient _client;
        private readonly TcpListener _listener;
        private readonly byte[] _presented;
        private readonly SslStream _receiving;
        private readonly SslStream _sending;
        private readonly TcpClient _server;

        private TlsPeer(
            TcpListener listener,
            TcpClient client,
            TcpClient server,
            SslStream receiving,
            SslStream sending,
            byte[] presented
        )
        {
            _listener = listener;
            _client = client;
            _server = server;
            _receiving = receiving;
            _sending = sending;
            _presented = presented;
            Peer = ScimEndpointPeer.FromTls(
                Access,
                receiving,
                (IPEndPoint)Assert.IsType<EndPoint>(server.Client.RemoteEndPoint, exactMatch: false),
                presented);
        }

        internal ScimEndpointPeer Peer { get; }

        public async ValueTask DisposeAsync()
        {
            Peer.Dispose();
            CryptographicOperations.ZeroMemory(_presented);
            await _receiving.DisposeAsync();
            await _sending.DisposeAsync();
            _server.Dispose();
            _client.Dispose();
            _listener.Dispose();
        }

        internal static async Task<TlsPeer> ConnectAsync(
            Keys keys,
            CancellationToken cancellationToken
        )
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var client = new TcpClient();
            var connect = client.ConnectAsync(
                IPAddress.Loopback,
                ((IPEndPoint)listener.LocalEndpoint).Port,
                cancellationToken);

            var server = await listener.AcceptTcpClientAsync(cancellationToken);
            await connect;
            var receiving = new SslStream(server.GetStream());
            var sending = new SslStream(client.GetStream());
            await Task.WhenAll(
                receiving.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions
                    {
                        ServerCertificate = keys.Server,
                        EnabledSslProtocols = SslProtocols.Tls12,
                        ClientCertificateRequired = true,
                        RemoteCertificateValidationCallback =
                            (_, peer, _, _) => peer?.GetCertHashString() == keys.Leaf.GetCertHashString(),
                    },
                    cancellationToken),
                sending.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions
                    {
                        TargetHost = "localhost",
                        EnabledSslProtocols = SslProtocols.Tls12,
                        ClientCertificates = [keys.Leaf],
                        RemoteCertificateValidationCallback = (_, certificate, _, _)
                            => certificate?.GetCertHashString() == keys.Server.GetCertHashString(),
                    },
                    cancellationToken));

            await sending.WriteAsync("valid"u8.ToArray(), cancellationToken);
            var presented = new byte[5];
            await receiving.ReadExactlyAsync(presented, cancellationToken);

            return new TlsPeer(listener, client, server, receiving, sending, presented);
        }
    }

    private sealed class Host : IScimEndpointAccessPolicy, IScimEndpointCredentials, IScimEndpointReverseDns,
        IScimEndpointRevocation, IScimPtrDiagnostics
    {
        private readonly Keys _keys;

        public Host(
            Keys keys
        )
        {
            _keys = keys;
        }

        internal ScimEndpointBindingId Credential { get; set; } = Id;
        internal ScimEndpointBindingId? Second { get; set; }
        internal bool Aggregate { get; set; }
        internal bool GrantSecondToken { get; set; }
        internal bool External { get; init; }
        internal bool Revoked { get; set; }
        internal bool NativeStatus { get; set; }
        internal X509Certificate2? TrustOverride { get; init; }
        internal Action? DuringTokenVerification { get; set; }
        internal bool PolicyChanged { get; set; }
        internal bool ValidOrigin { get; set; } = true;
        internal string Name { get; set; } = "peer.example";
        internal string PtrName { get; set; } = "PEER.example.";
        internal IPAddress? Address { get; set; }
        internal Func<ScimPtrEvidence, ScimPtrEvidence>? AlterEvidence { get; set; }
        internal string[] FirstPermissions { get; init; } = ["read"];
        internal string[] SecondPermissions { get; init; } = ["read"];
        internal ScimEndpointAuthentication Mode { get; init; } = ScimEndpointAuthentication.Both;
        internal ScimPtrResult Result { get; init; } = ScimPtrResult.Positive;
        internal DateTimeOffset Obtained { get; init; } = Now.AddMinutes(-1);
        internal DateTimeOffset Expires { get; init; } = Now.AddMinutes(1);
        internal TimeSpan? MaxStale { get; init; }
        internal int Uses { get; private set; }
        internal (ScimPtrResult?, ScimPtrUse) Observation { get; private set; }
        internal int Lookups { get; private set; }

        public Task<ScimEndpointSelection?> SelectAsync(
            ScimEndpointAccess access,
            ScimEndpointPeer peer,
            CancellationToken cancellationToken
        )
        {
            ScimEndpointGrant Grant(
                ScimEndpointBindingId id,
                string[] permissions
            ) => new(
                id,
                Mode,
                Mode is ScimEndpointAuthentication.Certificate or ScimEndpointAuthentication.Both
                    ? new ScimEndpointCertificate(Name, [TrustOverride ?? _keys.Root], [])
                    {
                        Revocation = NativeStatus
                            ? null
                            : this,
                    }
                    : null,
                permissions);

            return Task.FromResult<ScimEndpointSelection?>(
                new ScimEndpointSelection(
                    "policy-1",
                    Second is null
                        ? [Grant(Id, FirstPermissions)]
                        : [Grant(Id, FirstPermissions), Grant(Second, SecondPermissions)])
                {
                    Aggregate = Aggregate,
                    MaximumPtrStaleness = MaxStale,
                });
        }

        public Task<bool> UseIfCurrentAsync(
            ScimEndpointAccess access,
            ScimEndpointDecision decision,
            CancellationToken cancellationToken
        )
        {
            if (PolicyChanged
                || decision.ValidUntil <= Now
                || decision.PolicyRevision != "policy-1")
            {
                return Task.FromResult(false);
            }

            Uses++;

            return Task.FromResult(true);
        }

        public Task<bool> VerifyTokenAsync(
            ScimEndpointBindingId binding,
            ScimEndpointPeer peer,
            ReadOnlyMemory<byte> token,
            CancellationToken cancellationToken
        )
        {
            DuringTokenVerification?.Invoke();

            return Task.FromResult(
                (binding == Credential || (GrantSecondToken && binding == Second))
                && token.Span.SequenceEqual("valid"u8));
        }

        public Task<DateTimeOffset?> VerifyExternalAsync(
            ScimEndpointBindingId binding,
            ScimEndpointPeer peer,
            CancellationToken cancellationToken
        ) => Task.FromResult<DateTimeOffset?>(
            External && binding == Id
                ? Now.AddMinutes(1)
                : null);

        public Task<ScimPtrEvidence?> ResolveAsync(
            Guid probe,
            IPAddress peer,
            ScimEndpointBindingId binding,
            string policyRevision,
            CancellationToken cancellationToken
        )
        {
            Lookups++;
            var evidence = new ScimPtrEvidence(
                probe,
                Address ?? peer,
                binding,
                policyRevision,
                Result,
                [PtrName],
                Obtained,
                Expires,
                ValidOrigin);

            return Task.FromResult<ScimPtrEvidence?>(AlterEvidence?.Invoke(evidence) ?? evidence);
        }

        public Task<DateTimeOffset?> CheckAsync(
            ScimEndpointBindingId binding,
            X509Certificate2 certificate,
            X509Certificate2 issuer,
            CancellationToken cancellationToken
        ) => Task.FromResult<DateTimeOffset?>(
            !Revoked && issuer.Thumbprint == _keys.Root.Thumbprint && certificate.Thumbprint == _keys.Leaf.Thumbprint
                ? Now.AddMinutes(1)
                : null);

        public void Observe(
            ScimEndpointBindingId binding,
            string policyRevision,
            ScimPtrResult? lookup,
            ScimPtrUse use
        ) => Observation = (lookup, use);

        internal static async Task<ScimEndpointPeer> ProxyAsync(
            X509Certificate2? certificate,
            CancellationToken cancellationToken
        ) => Assert.IsType<ScimEndpointPeer>(
            await ScimEndpointPeer.FromTerminatorAsync(
                Access,
                Guid.NewGuid(),
                new Proxy(certificate),
                cancellationToken),
            exactMatch: false);

        internal Task<bool> UseAsync(
            ScimEndpointPeer peer,
            string token,
            CancellationToken cancellationToken
        ) => UseAsync(peer, token, Access, cancellationToken);

        internal Task<bool> UseAsync(
            ScimEndpointPeer peer,
            string token,
            ScimEndpointAccess access,
            CancellationToken cancellationToken
        ) => new ScimEndpointAccessEvaluator(this, this, this, new Clock(), this).TryUseAsync(
            access,
            peer,
            Encoding.UTF8.GetBytes(token),
            cancellationToken);
    }

    private sealed class Proxy : IScimEndpointTerminator
    {
        private readonly X509Certificate2? _certificate;

        public Proxy(
            X509Certificate2? certificate
        )
        {
            _certificate = certificate;
        }

        public Task<ScimEndpointAttestation?> VerifyAsync(
            ScimEndpointAccess access,
            Guid receivingRequest,
            CancellationToken cancellationToken
        ) => Task.FromResult<ScimEndpointAttestation?>(
            new ScimEndpointAttestation(
                receivingRequest,
                Guid.NewGuid(),
                access.Tenant,
                access.Service,
                IPAddress.Parse("192.0.2.1"),
                _certificate,
                Now.AddMinutes(2)) { TokenDigest = SHA256.HashData("valid"u8) });
    }

    private sealed class Clock : TimeProvider
    {
        private readonly Action? _onRead;

        public Clock(
            Action? onRead = null
        )
        {
            _onRead = onRead;
        }

        public override DateTimeOffset GetUtcNow()
        {
            _onRead?.Invoke();
            return Now;
        }
    }

    private sealed class Keys : IDisposable
    {
        public Keys(
            DateTimeOffset? leafFrom = null,
            DateTimeOffset? leafUntil = null
        )
        {
            using var ca = ECDsa.Create();
            var issuer = new CertificateRequest("CN=Scoped root", ca, HashAlgorithmName.SHA256);
            issuer.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            issuer.CertificateExtensions.Add(
                new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));

            Root = issuer.CreateSelfSigned(CertificatesFrom, CertificatesUntil);
            Leaf = Issue("CN=Client, O=Operator", "1.3.6.1.5.5.7.3.2", leafFrom, leafUntil);
            Server = Issue("CN=localhost", "1.3.6.1.5.5.7.3.1");
        }

        public X509Certificate2 Root { get; }
        public X509Certificate2 Leaf { get; }
        public X509Certificate2 Server { get; }

        public void Dispose()
        {
            Leaf.Dispose();
            Server.Dispose();
            Root.Dispose();
        }

        private X509Certificate2 Issue(
            string subject,
            string purpose,
            DateTimeOffset? from = null,
            DateTimeOffset? until = null
        )
        {
            using var key = ECDsa.Create();
            var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(purpose)], true));
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName("peer.example");
            names.AddDnsName("extra.example");
            request.CertificateExtensions.Add(names.Build());
            using var issued = request.Create(
                Root,
                from ?? CertificatesFrom.AddDays(1),
                until ?? CertificatesUntil.AddDays(-1),
                RandomNumberGenerator.GetBytes(16));

            return issued.CopyWithPrivateKey(key);
        }
    }
}
