using System.Security.Cryptography.X509Certificates;
using Doka.AspNetCore.Scim.Credentials;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.EndpointServices;

public sealed class ScimInstalledEndpointTests
{
    private static readonly ScimProvisioningScope s_scope = new("company", "inventory", "enroller");
    private static readonly ScimEndpointAccess s_command = new("company", "service", "telemetry", "meter-1", "read");

    [Fact]
    public async Task FromTerminatorAsync_TerminatorAttestsTheTokenDigest_ReturnsPeer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(cancellationToken);
        var app = await installation.EnrollAsync(cancellationToken);

        // Act
        using var peer = await ScimEndpointPeer.FromTerminatorAsync(
            s_command,
            Guid.NewGuid(),
            new Proxy(SHA256.HashData(app.Token)),
            cancellationToken);

        // Assert
        Assert.NotNull(peer);
    }

    [Fact]
    public async Task TryUseAsync_InstalledGrantWithIssuedToken_GrantsAccess()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(cancellationToken);
        var app = await installation.EnrollAsync(cancellationToken);
        installation.InstallGrant(app);

        // Act
        var granted = await installation.Evaluation.TryUseAsync(s_command, app.Peer, app.Token, cancellationToken);

        // Assert
        Assert.True(granted);
    }

    [Fact]
    public async Task UseIfCurrentAsync_DecisionAlreadyUsed_ReturnsFalse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(cancellationToken);
        var app = await installation.EnrollAsync(cancellationToken);
        installation.InstallGrant(app);
        await installation.Evaluation.TryUseAsync(s_command, app.Peer, app.Token, cancellationToken);

        // Act
        var reused = await installation.Policy.UseIfCurrentAsync(
            s_command,
            Assert.IsType<ScimEndpointDecision>(installation.Receipt, exactMatch: false),
            cancellationToken);

        // Assert
        Assert.False(reused);
    }

    [Theory]
    [InlineData("CredentialRevision")]
    [InlineData("Source")]
    [InlineData("ApplicationType")]
    [InlineData("ResourceRevision")]
    public async Task VerifyTokenAsync_BindingDiffersFromTheStoredCredential_ReturnsFalse(
        string difference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(cancellationToken);
        var app = await installation.EnrollAsync(cancellationToken);
        var binding = difference switch
        {
            "CredentialRevision" => app.Binding with { CredentialRevision = "old" },
            "Source" => app.Binding with { Source = "other" },
            "ApplicationType" => app.Binding with { ApplicationType = "deviceControl" },
            "ResourceRevision" => app.Binding with { ResourceRevision = app.Binding.ResourceRevision + 1 },
            _ => throw new ArgumentOutOfRangeException(nameof(difference)),
        };

        // Act
        var verified = await installation.Verifier.VerifyTokenAsync(binding, app.Peer, app.Token, cancellationToken);

        // Assert
        Assert.False(verified);
    }

    [Fact]
    public async Task VerifyTokenAsync_SecondInstallationWithItsOwnBindingAndToken_ReturnsTrue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(cancellationToken);
        await installation.EnrollAsync(cancellationToken);
        var other = await installation.EnrollWithoutPeerAsync(cancellationToken);

        // Act
        using var otherPeer = await ScimEndpointPeer.FromTerminatorAsync(
            s_command,
            Guid.NewGuid(),
            new Proxy(SHA256.HashData(other.Token)),
            cancellationToken);

        var verified = otherPeer is not null
            && await installation.Verifier.VerifyTokenAsync(other.Binding, otherPeer, other.Token, cancellationToken);

        // Assert
        Assert.NotNull(otherPeer);
        Assert.True(verified);
    }

    [Fact]
    public async Task VerifyTokenAsync_TokenAndPeerOfAnotherInstallation_ReturnsFalse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(cancellationToken);
        var app = await installation.EnrollAsync(cancellationToken);
        var other = await installation.EnrollAsync(cancellationToken);

        // Act
        var verified = await installation.Verifier.VerifyTokenAsync(
            app.Binding,
            other.Peer,
            other.Token,
            cancellationToken);

        // Assert
        Assert.False(verified);
    }

    [Fact]
    public async Task VerifyTokenAsync_BindingOfAnotherInstallation_ReturnsFalse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(cancellationToken);
        var app = await installation.EnrollAsync(cancellationToken);
        var other = await installation.EnrollAsync(cancellationToken);

        // Act
        var verified = await installation.Verifier.VerifyTokenAsync(
            other.Binding,
            app.Peer,
            app.Token,
            cancellationToken);

        // Assert
        Assert.False(verified);
    }

    [Fact]
    public async Task TryUseAsync_GrantWithdrawn_DeniesAccess()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(cancellationToken);
        var app = await installation.EnrollAsync(cancellationToken);
        installation.InstallGrant(app);
        installation.Policy.Withdraw(s_command);

        // Act
        var granted = await installation.Evaluation.TryUseAsync(s_command, app.Peer, app.Token, cancellationToken);

        // Assert
        Assert.False(granted);
    }

    [Fact]
    public async Task TryUseAsync_EndpointAppDeletedBeforeGrantInstalled_DeniesAccess()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var installation = await Installation.CreateAsync(cancellationToken);
        var app = await installation.EnrollAsync(cancellationToken);
        await installation.DeleteAsync(app, cancellationToken);
        installation.InstallGrant(app);

        // Act
        var granted = await installation.Evaluation.TryUseAsync(s_command, app.Peer, app.Token, cancellationToken);

        // Assert
        Assert.False(granted);
    }

    [Fact]
    public void ChooseAuthentication_SubjectNameWithoutDualReadiness_ChoosesCertificate()
    {
        // Arrange
        var policy = new ScimEndpointEnrollmentPolicy(new Agreement());

        // Act
        var chosen = policy.ChooseAuthentication(s_scope, "app", "telemetry", SubjectName());

        // Assert
        Assert.Equal(ScimEndpointAuthentication.Certificate, chosen);
    }

    [Fact]
    public void ChooseAuthentication_SubjectNameWithDualReadiness_ChoosesBoth()
    {
        // Arrange
        var policy = new ScimEndpointEnrollmentPolicy(new Agreement { Dual = true });

        // Act
        var chosen = policy.ChooseAuthentication(s_scope, "app", "telemetry", SubjectName());

        // Assert
        Assert.Equal(ScimEndpointAuthentication.Both, chosen);
    }

    [Fact]
    public void ChooseAuthentication_DualReadinessWithoutCertificateData_Throws503()
    {
        // Arrange
        var policy = new ScimEndpointEnrollmentPolicy(new Agreement { Dual = true });

        // Act
        var failureFailure = Record.Exception(() => policy.ChooseAuthentication(s_scope, "app", "telemetry", default));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(503, failure.Status);
    }

    [Fact]
    public void ChooseAuthentication_TrustAnchorsNotAdministered_Throws503()
    {
        // Arrange
        var authority = new Agreement
        {
            Dual = true,
            Anchors = false,
        };

        var policy = new ScimEndpointEnrollmentPolicy(authority);

        // Act
        var failureFailure = Record.Exception(()
            => policy.ChooseAuthentication(s_scope, "app", "telemetry", SubjectName()));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(503, failure.Status);
    }

    [Fact]
    public void ChooseAuthentication_OfferedRootNotExplicitlyAllowed_Throws403()
    {
        // Arrange
        using var root = CreateRoot();
        var authority = new Agreement
        {
            Dual = true,
            Anchors = false,
        };

        var policy = new ScimEndpointEnrollmentPolicy(authority);
        var offered = SubjectNameWithRoot(root);

        // Act
        var failureFailure = Record.Exception(() => policy.ChooseAuthentication(s_scope, "app", "telemetry", offered));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(403, failure.Status);
    }

    [Fact]
    public void ChooseAuthentication_OfferedRootExplicitlyAllowed_ChoosesBoth()
    {
        // Arrange
        using var root = CreateRoot();
        var policy = new ScimEndpointEnrollmentPolicy(AgreementAllowing(root));

        // Act
        var chosen = policy.ChooseAuthentication(s_scope, "app", "telemetry", SubjectNameWithRoot(root));

        // Assert
        Assert.Equal(ScimEndpointAuthentication.Both, chosen);
    }

    [Fact]
    public void ChooseAuthentication_EnrollmentBelongsToAnotherTenant_Throws403()
    {
        // Arrange
        using var root = CreateRoot();
        var policy = new ScimEndpointEnrollmentPolicy(AgreementAllowing(root));
        var foreign = new ScimProvisioningScope("other", "inventory", "enroller");
        var offered = SubjectNameWithRoot(root);

        // Act
        var failureFailure = Record.Exception(() => policy.ChooseAuthentication(foreign, "app", "telemetry", offered));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(failureFailure);
        Assert.Equal(403, failure.Status);
    }

    [Theory]
    [InlineData("Source")]
    [InlineData("EndpointApp")]
    [InlineData("ApplicationType")]
    [InlineData("Service")]
    [InlineData("PolicyRevision")]
    public void ChooseAuthentication_AgreementDiffersInOneMember_Throws403(
        string member
    )
    {
        // Arrange
        var authority = new Agreement
        {
            Alter = agreement => member switch
            {
                "Source" => agreement with { Source = "other" },
                "EndpointApp" => agreement with { EndpointApp = "other" },
                "ApplicationType" => agreement with { ApplicationType = "deviceControl" },
                "Service" => agreement with { Service = "" },
                "PolicyRevision" => agreement with { PolicyRevision = "" },
                _ => throw new ArgumentOutOfRangeException(nameof(member)),
            },
        };

        var policy = new ScimEndpointEnrollmentPolicy(authority);

        // Act
        var failure = Record.Exception(() => policy.ChooseAuthentication(s_scope, "app", "telemetry", SubjectName()));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    private static JsonElement SubjectName() => JsonSerializer.SerializeToElement(new { subjectName = "peer.example" });

    private static JsonElement SubjectNameWithRoot(
        X509Certificate2 root
    ) => JsonSerializer.SerializeToElement(
        new
        {
            subjectName = "peer.example",
            rootCA = Convert.ToBase64String(root.RawData),
        });

    private static X509Certificate2 CreateRoot()
    {
        using var key = ECDsa.Create();
        var request = new CertificateRequest("CN=Scoped root", key, HashAlgorithmName.SHA256);

        // WHY: The platform validates the certificate against the system clock, and it may refuse a certificate with a
        // validity far longer than the run, so the window is placed around now.
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
    }

    private static Agreement AgreementAllowing(
        X509Certificate2 root
    ) => new()
    {
        Dual = true,
        Anchors = false,
        Allowed = root.GetCertHashString(HashAlgorithmName.SHA256),
    };

    private sealed record EnrolledApp(
        string Id,
        byte[] Token,
        ScimEndpointBindingId Binding,
        ScimEndpointPeer Peer
    );

    private sealed record EnrolledCredential(
        string Id,
        byte[] Token,
        ScimEndpointBindingId Binding
    );

    private sealed class Installation : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContext _db;
        private readonly HashSet<string> _knownCredentials = new(StringComparer.Ordinal);
        private readonly List<ScimEndpointPeer> _peers = [];
        private readonly List<byte[]> _tokens = [];
        private readonly EfScimStore<DbContext> _writer;

        private Installation(
            SqliteConnection connection,
            DbContext db
        )
        {
            _connection = connection;
            _db = db;
            var enrollment = new Agreement();
            var credentials = new ScimDeviceCredentialStore(
                new ScimDeviceCredentialProtection(new ScimReplaceableKeyRing()),
                disclosure: enrollment,
                endpoints: new ScimEndpointEnrollmentPolicy(enrollment));

            _writer = new EfScimStore<DbContext>(
                db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                [],
                devices: credentials,
                dataProtection: new ScimReplaceableKeyRing());

            Policy = new ScimInstalledEndpointAccess((_, proof) => Receipt = proof);
            Verifier = new EfScimEndpointCredentials<DbContext>(db, credentials);
            Evaluation = new ScimEndpointAccessEvaluator(Policy, Verifier);
        }

        internal ScimInstalledEndpointAccess Policy { get; }
        internal EfScimEndpointCredentials<DbContext> Verifier { get; }
        internal ScimEndpointAccessEvaluator Evaluation { get; }
        internal ScimEndpointDecision? Receipt { get; private set; }

        public async ValueTask DisposeAsync()
        {
            foreach (var peer in _peers)
            {
                peer.Dispose();
            }

            foreach (var token in _tokens)
            {
                CryptographicOperations.ZeroMemory(token);
            }

            await _db.DisposeAsync();
            await _connection.DisposeAsync();
        }

        internal static async Task<Installation> CreateAsync(
            CancellationToken cancellationToken
        )
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync(cancellationToken);
            var db = new DbContext(
                new DbContextOptionsBuilder()
                    .UseSqlite(connection, provider => provider.UseScim())
                    .UseScimStore()
                    .Options);

            await db.Database.EnsureCreatedAsync(cancellationToken);

            return new Installation(connection, db);
        }

        internal async Task<EnrolledCredential> EnrollWithoutPeerAsync(
            CancellationToken cancellationToken
        )
        {
            var type = ScimDeviceResourceTypes.EndpointApp;
            var body = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { type.BaseSchema.Id },
                        applicationType = "telemetry",
                        applicationName = "meters",
                    }),
                type);

            var created = await _writer.CreateAsync(s_scope, type, body, cancellationToken);
            var id = Assert.IsType<string>(
                created
                    .Resource
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);

            var token = Encoding.UTF8.GetBytes(
                Assert.IsType<string>(
                    created
                        .Resource
                        .GetProperty("clientToken")
                        .GetString(),
                    exactMatch: false));

            _tokens.Add(token);
            var records = await _db
                .Set<ScimDeviceCredentialRecord>()
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var stored = records.Single(row => !_knownCredentials.Contains(row.CredentialKey));
            _knownCredentials.Add(stored.CredentialKey);
            var binding = new ScimEndpointBindingId(
                "company",
                "inventory",
                "service",
                "telemetry",
                id,
                created.Revision,
                stored.AssignmentId);

            return new EnrolledCredential(id, token, binding);
        }

        internal async Task<EnrolledApp> EnrollAsync(
            CancellationToken cancellationToken
        )
        {
            var credential = await EnrollWithoutPeerAsync(cancellationToken);
            var peer = await ScimEndpointPeer.FromTerminatorAsync(
                    s_command,
                    Guid.NewGuid(),
                    new Proxy(SHA256.HashData(credential.Token)),
                    cancellationToken)
                ?? throw new InvalidOperationException("The terminator did not attest the connection.");

            _peers.Add(peer);

            return new EnrolledApp(credential.Id, credential.Token, credential.Binding, peer);
        }

        internal void InstallGrant(
            EnrolledApp app
        ) => Policy.Install(
            s_command,
            [new ScimEndpointGrant(app.Binding, ScimEndpointAuthentication.Token, null, ["read"])]);

        internal Task DeleteAsync(
            EnrolledApp app,
            CancellationToken cancellationToken
        ) => _writer.DeleteAsync(s_scope, ScimDeviceResourceTypes.EndpointApp, app.Id, null, cancellationToken);
    }

    private sealed class Proxy : IScimEndpointTerminator
    {
        private readonly byte[] _digest;

        public Proxy(
            byte[] digest
        )
        {
            _digest = digest;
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
                IPAddress.Loopback,
                null,
                new DateTimeOffset(
                    2100,
                    1,
                    1,
                    0,
                    0,
                    0,
                    TimeSpan.Zero)) { TokenDigest = _digest });
    }

    private sealed class Agreement : IScimEndpointEnrollmentAuthority, IScimDeviceCredentialDisclosure
    {
        internal bool Anchors { get; init; } = true;
        internal bool Dual { get; init; }
        internal string? Allowed { get; init; }
        internal Func<ScimEndpointEnrollment, ScimEndpointEnrollment> Alter { get; init; } = agreement => agreement;

        public string GetRevision(
            ScimProvisioningScope scope
        ) => "fixture-policy-v1";

        public bool CanRead(
            ScimProvisioningScope scope,
            string resourceId,
            string schemaId,
            string attribute
        ) => scope.ActorId == "enroller";

        public ScimEndpointEnrollment? Resolve(
            ScimProvisioningScope scope,
            string resourceId,
            string applicationType,
            string? subjectName
        ) => scope.ActorId == "enroller"
            ? Alter(
                new ScimEndpointEnrollment(
                    "company",
                    "inventory",
                    resourceId,
                    applicationType,
                    "service",
                    "p1",
                    Allowed is null
                        ? []
                        : [Allowed],
                    Anchors,
                    Dual))
            : null;
    }
}
