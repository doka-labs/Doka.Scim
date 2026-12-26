using Doka.Scim.Protocol.Admission;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdmissionQueueSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task EnterAsync_EveryUpdateLostToOtherHosts_Rejects503AfterTenAttempts(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lost = new LostUpdates();
        await using var node = BuildNode(database, new ParkingClock(), lost);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        lost.LoseNext(LostUpdates.EntryAttempts);

        // Act
        var failure = await Record.ExceptionAsync(async ()
            => await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken));

        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        var rejected = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(503, rejected.Status);
        Assert.Null(rejected.ScimType);
        Assert.Equal("The SCIM operation capacity could not be confirmed.", rejected.Message);
        Assert.Equal(LostUpdates.EntryAttempts, lost.Lost);
        Assert.Empty(outstanding);
    }

    [Theory]
    [DatabaseLines]
    public async Task EnterAsync_LastAttemptWinsItsUpdate_GrantsOnePermit(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lost = new LostUpdates();
        await using var node = BuildNode(database, new ParkingClock(), lost);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        lost.LoseNext(LostUpdates.EntryAttempts - 1);

        // Act
        await using var permit = await admission.EnterAsync(ScimAdmissionUse.Request, cancellationToken);
        var outstanding = await admission.GetOutstandingAsync(cancellationToken);

        // Assert
        Assert.Equal(LostUpdates.EntryAttempts - 1, lost.Lost);
        Assert.Single(outstanding);
    }

    [Theory]
    [DatabaseLines]
    public async Task DisposeAsync_MoreLostUpdatesThanAnEntryTolerates_StillReturnsThePermit(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lost = new LostUpdates();
        await using var node = BuildNode(database, new ParkingClock(), lost);
        var admission = await StartAsync(node, Waiting(1, null), cancellationToken);
        var held = await HoldAsync(admission, 1, cancellationToken);
        lost.LoseNext(LostUpdates.EntryAttempts + 2);

        // Act
        await held[0]
            .DisposeAsync();

        // Assert
        Assert.Equal(LostUpdates.EntryAttempts + 2, lost.Lost);
        await AssertReusableAsync(admission, cancellationToken);
    }

    /// <summary>
    /// Lets updates of the admission state report no changed row, as if another host had changed it in between.
    /// </summary>
    private sealed class LostUpdates : DbCommandInterceptor
    {
        internal const int EntryAttempts = 10;

        private int _lost;
        private int _remaining;

        /// <summary>Gets the number of updates that were lost since the last call of <see cref="LoseNext" />.</summary>
        internal int Lost => Volatile.Read(ref _lost);

        internal void LoseNext(
            int updates
        )
        {
            Volatile.Write(ref _lost, 0);
            Volatile.Write(ref _remaining, updates);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Volatile.Read(ref _remaining) == 0)
            {
                return ValueTask.FromResult(result);
            }

            Interlocked.Decrement(ref _remaining);
            Interlocked.Increment(ref _lost);

            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(0));
        }
    }
}
