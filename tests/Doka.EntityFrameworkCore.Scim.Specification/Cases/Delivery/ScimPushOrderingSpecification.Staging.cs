using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    // WHY: A publisher of a feed must neither wait for nor fail because of another publisher of the same feed. The
    // first publisher is held at its insert, so the second one publishes while the first is still uncommitted.
    [Theory]
    [DatabaseLines]
    public async Task StageAsync_SecondPublisherOfTheFeedWhileTheFirstIsUncommitted_StoresBothUnnumbered(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await PublisherRace.StartAsync(database, cancellationToken);

        // Act
        var errors = await race.RunAsync();

        // Assert
        Assert.True(race.SecondFinishedFirst);
        Assert.Equal([null, null], errors);
        Assert.Equal(
            [
                (ScimPushOrderingValues.PushLab.First.Id, (long?)null),
                (ScimPushOrderingValues.PushLab.Dependent.Id, null),
                (ScimPushOrderingValues.PushLab.Independent.Id, null),
            ],
            await race.ReadOrdersAsync());
    }

    // WHY: Both publishers find no row before their units, so the primary key decides. The held one loses its insert
    // and must take the stored row for its own.
    [Theory]
    [DatabaseLines]
    public async Task StageAsync_SecondPublisherOfTheSameItemWhileTheFirstIsUncommitted_StoresItOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await PublisherRace.StartAsync(database, cancellationToken);

        // Act
        var errors = await race.RunAsync(ScimPushOrderingValues.PushLab.Dependent);

        // Assert
        Assert.True(race.SecondFinishedFirst);
        Assert.Equal([null, null], errors);
        Assert.Equal(
            [
                (ScimPushOrderingValues.PushLab.First.Id, (long?)null),
                (ScimPushOrderingValues.PushLab.Dependent.Id, null),
            ],
            await race.ReadOrdersAsync());
    }

    // WHY: The feed order follows the publication time, not the commit order: the first publisher publishes earlier
    // but commits after the second one.
    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_PublicationsCommittedOutOfTheirPublicationOrder_NumbersThemInPublicationOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await PublisherRace.StartAsync(database, cancellationToken);
        if ((await race.RunAsync()).Any(error => error is not null)
            || !race.SecondFinishedFirst)
        {
            throw new InvalidOperationException("A publisher of the arrangement failed.");
        }

        // Act
        await race.BeginAsync();

        // Assert
        Assert.Equal(
            [
                (ScimPushOrderingValues.PushLab.First.Id, (long?)1),
                (ScimPushOrderingValues.PushLab.Dependent.Id, 2),
                (ScimPushOrderingValues.PushLab.Independent.Id, 3),
            ],
            await race.ReadOrdersAsync());
    }

    /// <summary>
    /// Two publishers of one feed after a first stored item: the first is held at its insert, the second publishes
    /// meanwhile, and the first resumes once the second waits or has finished.
    /// </summary>
    private sealed class PublisherRace : IAsyncDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly ScimDecisionGate _gate;
        private readonly ScimCommandHold _hold;
        private readonly ScimAdapterHost _host;
        private readonly AsyncServiceScope _observer;

        private PublisherRace(
            ScimAdapterHost host,
            ScimDecisionGate gate,
            ScimCommandHold hold,
            CancellationToken cancellationToken
        )
        {
            _host = host;
            _gate = gate;
            _hold = hold;
            _cancellationToken = cancellationToken;
            _observer = host.CreateScope();
        }

        /// <summary>Gets whether the second publisher had finished before the first one went on.</summary>
        internal bool SecondFinishedFirst { get; private set; }

        private ScimAdapterContext Observer => _observer.ServiceProvider.GetRequiredService<ScimAdapterContext>();

        public async ValueTask DisposeAsync()
        {
            await _observer.DisposeAsync();
            await _host.DisposeAsync();
        }

        internal static async Task<PublisherRace> StartAsync(
            ScimTestDatabase database,
            CancellationToken cancellationToken
        )
        {
            var gate = new ScimDecisionGate();
            var hold = new ScimCommandHold(
                command => ScimDecisionGate.IsStatement(command, "INSERT", "ScimSecurityEventDeliveries"),
                gate,

                // WHY: SQLite admits one writer, so there the first publisher commits before the second one starts.
                database.Engine is not "sqlite");

            var host = await ScimAdapterHost.StartAsync(
                database,
                _ => { },
                options => options.AddInterceptors(gate, hold),
                cancellationToken);

            var race = new PublisherRace(host, gate, hold, cancellationToken);
            await race
                ._observer
                .ServiceProvider
                .GetRequiredService<IScimSetStore>()
                .StageAsync(
                    ScimPushOrderingValues.PushLab.Feed,
                    false,
                    ScimPushOrderingValues.PushLab.First,
                    PushLab.Digest,
                    cancellationToken);

            return race;
        }

        /// <summary>
        /// Runs both publishers and returns their errors, the held one first; the second publishes its own item unless
        /// the case names another one.
        /// </summary>
        internal async Task<Exception?[]> RunAsync(
            ScimSetItem? secondItem = null
        )
        {
            await using var first = _host.CreateScope();
            await using var second = _host.CreateScope();
            _hold.Start();
            var leading = Stage(first, ScimPushOrderingValues.PushLab.Dependent);
            await _hold.Holding.WaitAsync(_cancellationToken);
            var racing = Stage(second, secondItem ?? ScimPushOrderingValues.PushLab.Independent);
            await ScimLockWait.BlockedOrDoneAsync(Observer, racing, _cancellationToken);
            SecondFinishedFirst = racing.IsCompleted;
            _gate.Reach();

            return [await Record.ExceptionAsync(() => leading), await Record.ExceptionAsync(() => racing)];
        }

        /// <summary>Lets a push worker read the feed, which numbers the committed items.</summary>
        internal async Task BeginAsync()
        {
            await using var worker = _host.CreateScope();
            await worker
                .ServiceProvider
                .GetRequiredService<IScimPushStore>()
                .BeginAsync(
                    ScimPushOrderingValues.PushLab.Feed,
                    ScimPushOrderingValues.PushLab.Policy,
                    _cancellationToken);
        }

        /// <summary>The ids and feed orders of the stored items, in publication order.</summary>
        internal async Task<(string Id, long? Order)[]> ReadOrdersAsync()
        {
            var rows = await Observer
                .Set<ScimSetDelivery>()
                .AsNoTracking()
                .OrderBy(row => row.Created)
                .Select(row => new
                {
                    row.Id,
                    row.DispatchOrder,
                })
                .ToArrayAsync(_cancellationToken);

            return rows
                .Select(row => (row.Id, row.DispatchOrder))

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        private Task Stage(
            AsyncServiceScope scope,
            ScimSetItem item
        ) => scope
            .ServiceProvider
            .GetRequiredService<IScimSetStore>()
            .StageAsync(ScimPushOrderingValues.PushLab.Feed, false, item, PushLab.Digest, _cancellationToken);
    }
}
