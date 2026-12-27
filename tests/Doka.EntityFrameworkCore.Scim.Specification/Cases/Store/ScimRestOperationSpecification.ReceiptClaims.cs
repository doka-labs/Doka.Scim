using Doka.Scim.Protocol.Rest;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimRestOperationSpecification<TServer>
{
    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task CompleteAsync_KeyWasReservedAgainAfterItsExpiry_KeepsTheNewReservationAndItsReceipt(
        int databaseLevel,
        int efLevel,
        bool sameRequest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var first = host.CreateScope();
        await using var second = host.CreateScope();
        var (late, lateClaim) = await ReserveAsync(first, [1], -1, cancellationToken);
        byte[] fingerprint =
        [
            sameRequest
                ? (byte)1
                : (byte)2,
        ];

        var (current, currentClaim) = await ReserveAsync(second, fingerprint, 1, cancellationToken);
        var context = second.ServiceProvider.GetRequiredService<ScimAdapterContext>();

        // Act
        var settledLate = await late.CompleteAsync(
            Key(1),
            lateClaim,
            new ScimIdempotencyReceipt(200, "late", null),
            cancellationToken);

        var afterLate = Assert.Single(await ReadReceiptsAsync(context, cancellationToken));
        var receipt = new ScimIdempotencyReceipt(201, "current", null);
        var settled = await current.CompleteAsync(Key(1), currentClaim, receipt, cancellationToken);
        var repeated = await current.CompleteAsync(Key(1), currentClaim, receipt, cancellationToken);

        // Assert
        var row = Assert.Single(await ReadReceiptsAsync(context, cancellationToken));
        Assert.Equal((false, true, true), (settledLate, settled, repeated));
        Assert.Null(afterLate.Status);
        Assert.Equal(fingerprint, afterLate.Fingerprint);
        Assert.Equal((201, "current"), (row.Status, row.ResourceId));
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task ReleaseAsync_KeyWasReservedAgainAfterItsExpiry_KeepsTheNewReservation(
        int databaseLevel,
        int efLevel,
        bool sameRequest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var first = host.CreateScope();
        await using var second = host.CreateScope();
        var (late, lateClaim) = await ReserveAsync(first, [1], -1, cancellationToken);
        byte[] fingerprint =
        [
            sameRequest
                ? (byte)1
                : (byte)2,
        ];

        var (current, currentClaim) = await ReserveAsync(second, fingerprint, 1, cancellationToken);
        var context = second.ServiceProvider.GetRequiredService<ScimAdapterContext>();

        // Act
        var releasedLate = await late.ReleaseAsync(Key(1), lateClaim, cancellationToken);
        var afterLate = await ReadReceiptsAsync(context, cancellationToken);
        var released = await current.ReleaseAsync(Key(1), currentClaim, cancellationToken);

        // Assert
        Assert.Equal((false, true), (releasedLate, released));
        Assert.Equal(
            fingerprint,
            Assert.Single(afterLate)
                .Fingerprint);

        Assert.Empty(await ReadReceiptsAsync(context, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReserveAsync_ReservationOfTheSameClaimExists_RecognizesItAsItsOwn(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        await using var scope = host.CreateScope();
        var (store, claim) = await ReserveAsync(scope, [1], 1, cancellationToken);

        // Act
        var held = await store.ReserveAsync(Key(1), claim, [1], DateTimeOffset.UtcNow.AddHours(1), cancellationToken);

        // Assert
        Assert.Null(held);
    }

    private static async Task<(IScimIdempotencyStore Store, Guid Claim)> ReserveAsync(
        AsyncServiceScope scope,
        byte[] fingerprint,
        int expiresInHours,
        CancellationToken cancellationToken
    )
    {
        var store = scope.ServiceProvider.GetRequiredService<IScimIdempotencyStore>();
        var claim = Guid.NewGuid();
        var held = await store.ReserveAsync(
            Key(1),
            claim,
            fingerprint,
            DateTimeOffset.UtcNow.AddHours(expiresInHours),
            cancellationToken);

        Assert.Null(held);

        return (store, claim);
    }
}
