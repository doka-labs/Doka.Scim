using Doka.EntityFrameworkCore.Scim.Specification.Infrastructure;
using Doka.Scim.Protocol.Credentials;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The temporary voucher copy of an FDO transfer: its keys, deadline, workers and retention.</summary>
public abstract partial class ScimFdoTransferSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimFdoTransferSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OwnerFailsTransientlyFirst_HandsOverTheSameMessageAndVoucherAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        var setup = new ScimFdoLabSettings
        {
            Clock = clock,
            Importing = (import, _) => Task.FromResult(
                import == 1
                    ? new ScimFdoOwnerResult(ScimTargetOutcome.Transient)
                    : null),
        };

        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeCreatedAsync();
        var first = await lab.DispatchAsync();
        clock.Advance(TimeSpan.FromMinutes(1));

        // Act
        var second = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Retrying, first);
        Assert.Equal(ScimDeliveryProgress.Confirmed, second);
        Assert.Equal(2, lab.DeliveryOwner.Imports.Count);
        Assert.Equal(lab.DeliveryOwner.Imports[0], lab.DeliveryOwner.Imports[1]);
        Assert.Equal(ScimFdoDeliveryLab.Voucher, lab.DeliveryOwner.Imports[1].Voucher);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_AnotherInstanceAfterAKeyRotation_DeliversWithTheOriginalDeadline(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        using var ring = new ScimPersistentKeyRing();
        await using var lab = await StartAsync(
            database,
            new ScimFdoLabSettings { HostKeys = ring.Open() },
            cancellationToken);

        await lab.ArrangeCreatedAsync();
        var expires = (await lab.ReadTransferAsync()).ExpiresTicks;
        ring.Rotate();
        await using var restarted = await StartAsync(
            database,
            new ScimFdoLabSettings { HostKeys = ring.Open() },
            cancellationToken);

        // Act
        var progress = await restarted.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(
            ScimFdoDeliveryLab.Voucher,
            Assert.Single(restarted.DeliveryOwner.Imports)
                .Voucher);

        Assert.Equal(expires, (await restarted.ReadTransferAsync()).ExpiresTicks);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_KeysOfTheEnvelopeWereRevoked_BlocksWithoutAnImport(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        using var ring = new ScimPersistentKeyRing();
        await using var lab = await StartAsync(
            database,
            new ScimFdoLabSettings { HostKeys = ring.Open() },
            cancellationToken);

        await lab.ArrangeCreatedAsync();
        ring.RevokeAll();
        await using var restarted = await StartAsync(
            database,
            new ScimFdoLabSettings { HostKeys = ring.Open() },
            cancellationToken);

        // Act
        var progress = await restarted.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Blocked, progress);
        Assert.Empty(restarted.DeliveryOwner.Imports);
        Assert.Equal(ScimDeliveryState.Blocked, (await restarted.ReadMessageAsync()).State);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_HostTransferProtectionAndLifetime_DeliversWithinTheHostDeadline(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var clock = new ScimFdoLabClock(true);
        var protection = new HostProtection();
        var setup = new ScimFdoLabSettings
        {
            Clock = clock,
            TransferProtection = protection,
            Lifetime = TimeSpan.FromHours(2),
        };

        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeCreatedAsync();
        var transfer = await lab.ReadTransferAsync();

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal(
            clock
                .GetUtcNow()
                .AddHours(2)
                .UtcTicks,
            transfer.ExpiresTicks);

        Assert.Equal(1, protection.Opened);
        Assert.Equal(
            ScimFdoDeliveryLab.Voucher,
            Assert.Single(lab.DeliveryOwner.Imports)
                .Voucher);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_TransferProtectionFails_StoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var setup = new ScimFdoLabSettings { TransferProtection = new HostProtection { Fails = true } };
        await using var lab = await StartAsync(database, setup, cancellationToken);

        // Act
        var error = await lab.TryCreateAsync(ScimFdoDeliveryLab.Scope);

        // Assert
        Assert.NotNull(error);
        Assert.False(lab.Interruption.Fired);
        var rows = await lab.CountRowsAsync();
        Assert.Equal([0, 0, 0, 0, 0], rows);
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_OwnerImportsWhileAnotherWorkerDispatches_ImportsOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var other = await StartAsync(database, new ScimFdoLabSettings(), cancellationToken);
        var competing = new List<ScimDeliveryProgress>();
        var setup = new ScimFdoLabSettings { Importing = DispatchDuringTheImport(other, competing) };

        await using var lab = await StartAsync(database, setup, cancellationToken);
        await lab.ArrangeCreatedAsync();

        // Act
        var progress = await lab.DispatchAsync();

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Equal([ScimDeliveryProgress.Idle], competing);
        Assert.Single(lab.DeliveryOwner.Imports);
        Assert.Empty(other.DeliveryOwner.Imports);
    }

    private static Task<ScimFdoDeliveryLab> StartAsync(
        ScimTestDatabase database,
        ScimFdoLabSettings setup,
        CancellationToken cancellationToken
    ) => ScimFdoDeliveryLab.StartAsync(builder => database.UseScim(builder, "Device_"), cancellationToken, setup);

    /// <summary>Lets another worker dispatch while the owner imports, and records its progress.</summary>
    private static Func<int, CancellationToken, Task<ScimFdoOwnerResult?>> DispatchDuringTheImport(
        ScimFdoDeliveryLab other,
        List<ScimDeliveryProgress> progress
    ) => async (_, _) =>
    {
        progress.Add(await other.DispatchAsync());

        return null;
    };

    private sealed class HostProtection : IScimFdoTransferProtection
    {
        private const byte Mask = 0x5A;

        internal bool Fails { get; init; }

        internal int Opened { get; private set; }

        public byte[] Protect(
            ScimFdoTransferBinding binding,
            byte[] pem
        ) => Fails
            ? throw new CryptographicException("The host key service is unavailable.")
            : pem
                .Select(value => (byte)(value ^ Mask))
                .ToArray();

        public byte[] Unprotect(
            ScimFdoTransferBinding binding,
            byte[] envelope
        )
        {
            Opened++;

            return envelope
                .Select(value => (byte)(value ^ Mask))
                .ToArray();
        }
    }
}
