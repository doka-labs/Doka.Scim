namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimDeviceStorageSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task TryUseAsync_InstalledGrant_AdmitsWithoutChangingTheStoredApp(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        using var app = await EnrollAsync(lab, TestContext.Current.CancellationToken);
        var installed = Install(app.Binding);
        var before = await CountsAsync(lab);

        // Act
        var granted = await lab.TryUseAsync(installed, ScimDeviceStorageLab.Access, app.TlsPeer, app.Token);

        // Assert
        Assert.True(granted);
        Assert.Equal(before, await CountsAsync(lab));
        Assert.Equal(
            app.Binding.ResourceRevision,
            (await lab.ReadAsync(ScimDeviceStorageLab.EndpointApp, app.Id)).Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task TryUseAsync_WithdrawnGrant_DeniesWithoutChangingTheStoredApp(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        using var app = await EnrollAsync(lab, TestContext.Current.CancellationToken);
        var installed = Install(app.Binding);
        installed.Withdraw(ScimDeviceStorageLab.Access);
        var before = await CountsAsync(lab);

        // Act
        var granted = await lab.TryUseAsync(installed, ScimDeviceStorageLab.Access, app.TlsPeer, app.Token);

        // Assert
        Assert.False(granted);
        Assert.Equal(before, await CountsAsync(lab));
        Assert.Equal(
            app.Binding.ResourceRevision,
            (await lab.ReadAsync(ScimDeviceStorageLab.EndpointApp, app.Id)).Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task TryUseAsync_AppDeletedAfterTheInstallation_Denies(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        using var app = await EnrollAsync(lab, TestContext.Current.CancellationToken);
        var installed = Install(app.Binding);
        await lab.DeleteAsync(ScimDeviceStorageLab.EndpointApp, app.Id);

        // Act
        var granted = await lab.TryUseAsync(installed, ScimDeviceStorageLab.Access, app.TlsPeer, app.Token);

        // Assert
        Assert.False(granted);
    }

    [Theory]
    [DatabaseLines]
    public async Task TryUseAsync_AppChangedAfterTheInstallation_DeniesTheOldRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        using var app = await EnrollAsync(lab, TestContext.Current.CancellationToken);
        var installed = Install(app.Binding);
        await lab.PatchAsync(
            ScimDeviceStorageLab.EndpointApp,
            app.Id,
            """{"op":"replace","path":"applicationName","value":"renamed"}""");

        // Act
        var granted = await lab.TryUseAsync(installed, ScimDeviceStorageLab.Access, app.TlsPeer, app.Token);

        // Assert
        Assert.False(granted);
    }

    [Theory]
    [DatabaseLines("Source")]
    [DatabaseLines("ApplicationType")]
    [DatabaseLines("ResourceRevision")]
    [DatabaseLines("CredentialRevision")]
    public async Task VerifyTokenAsync_BindingDiffersInOneMember_ReturnsFalse(
        int databaseLevel,
        int efLevel,
        string member
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        using var app = await EnrollAsync(lab, TestContext.Current.CancellationToken);
        var binding = member switch
        {
            "Source" => app.Binding with { Source = "other" },
            "ApplicationType" => app.Binding with { ApplicationType = "deviceControl" },
            "ResourceRevision" => app.Binding with { ResourceRevision = app.Binding.ResourceRevision + 1 },
            "CredentialRevision" => app.Binding with { CredentialRevision = "old" },
            _ => throw new ArgumentOutOfRangeException(nameof(member)),
        };

        // Act
        var verified = await lab.VerifyTokenAsync(binding, app.TlsPeer, app.Token);

        // Assert
        Assert.False(verified);
        Assert.True(await lab.VerifyTokenAsync(app.Binding, app.TlsPeer, app.Token));
    }

    [Theory]
    [DatabaseLines]
    public async Task VerifyTokenAsync_TokenAndPeerOfAnotherApp_ReturnsFalse(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await StartAsync(databaseLevel, efLevel);
        using var app = await EnrollAsync(lab, TestContext.Current.CancellationToken);
        using var other = await EnrollAsync(lab, TestContext.Current.CancellationToken);

        // Act
        var verified = await lab.VerifyTokenAsync(app.Binding, other.TlsPeer, other.Token);

        // Assert
        Assert.False(verified);
    }

    private static async Task<EnrolledApp> EnrollAsync(
        ScimDeviceStorageLab lab,
        CancellationToken cancellationToken
    )
    {
        var created = await lab.CreateAsync(
            ScimDeviceStorageLab.EndpointApp,
            TokenApp("collector")
                .Replace("deviceControl", "telemetry", StringComparison.Ordinal));

        var id = ScimDeviceStorageLab.IdOf(created);
        var token = Encoding.UTF8.GetBytes(
            created
                .Resource
                .GetProperty("clientToken")
                .GetString()
            ?? throw new InvalidOperationException("The app has no token."));

        var peer = await ScimEndpointPeer.FromTerminatorAsync(
                ScimDeviceStorageLab.Access,
                Guid.NewGuid(),
                new Terminator(SHA256.HashData(token)),
                cancellationToken)
            ?? throw new InvalidOperationException("The terminator did not attest the connection.");

        return new EnrolledApp(
            id,
            token,
            new ScimEndpointBindingId(
                ScimDeviceStorageLab.Scope.TenantId,
                ScimDeviceStorageLab.Scope.SourceId,
                "service",
                "telemetry",
                id,
                created.Revision,
                await lab.ReadAssignmentAsync(id)),
            peer);
    }

    private static ScimInstalledEndpointAccess Install(
        ScimEndpointBindingId binding
    )
    {
        var installed = new ScimInstalledEndpointAccess((_, _) => { });
        installed.Install(
            ScimDeviceStorageLab.Access,
            [new ScimEndpointGrant(binding, ScimEndpointAuthentication.Token, null, ["read"])]);

        return installed;
    }

    private static async Task<(int Resources, int Journal, int Messages)> CountsAsync(
        ScimDeviceStorageLab lab
    ) => (await lab.CountAsync<ScimResourceRecord>(), await lab.CountAsync<ScimJournalEntry>(),
        await lab.CountAsync<ScimDeliveryMessage>());

    private sealed class EnrolledApp : IDisposable
    {
        internal EnrolledApp(
            string id,
            byte[] token,
            ScimEndpointBindingId binding,
            ScimEndpointPeer peer
        )
        {
            Id = id;
            Token = token;
            Binding = binding;
            TlsPeer = peer;
        }

        internal string Id { get; }

        internal byte[] Token { get; }

        internal ScimEndpointBindingId Binding { get; }

        internal ScimEndpointPeer TlsPeer { get; }

        public void Dispose() => TlsPeer.Dispose();
    }

    /// <summary>A TLS terminator that saw the token of the connection.</summary>
    private sealed class Terminator : IScimEndpointTerminator
    {
        private readonly byte[] _digest;

        public Terminator(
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
                DateTimeOffset.UtcNow.AddHours(1)) { TokenDigest = _digest });
    }
}
