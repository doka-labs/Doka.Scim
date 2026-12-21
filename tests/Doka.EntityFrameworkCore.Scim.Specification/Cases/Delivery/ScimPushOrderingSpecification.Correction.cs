using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ApplyOrderProofAsync_SameGapProofTwice_RecordsItOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(
            database,
            "INSERT",
            "ScimSecurityEventPrerequisites",
            cancellationToken);

        var services = race.Arrangement.ServiceProvider;
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var item = ScimPushOrderingValues.PushLab.Independent;
        await services
            .GetRequiredService<IScimSetStore>()
            .StageAsync(feed, false, item, PushLab.Digest, cancellationToken);

        Assert.True(
            await services
                .GetRequiredService<IScimSetTerminationStore>()
                .EndAsync(feed, Termination(item), cancellationToken));

        Task<bool> ApplyAsync(
            IServiceProvider worker
        ) => worker
            .GetRequiredService<IScimPushStore>()
            .ApplyOrderProofAsync(
                feed,
                item.Id,
                (_, _, _) => Task.FromResult<ScimPushOrderEvidence?>(
                    new ScimPushOrderEvidence
                    {
                        EvidenceId = Guid.NewGuid(),
                        ReconciledTerminalGap = true,
                    }),
                cancellationToken);

        // Act
        var outcomes = await race.RunAsync(ApplyAsync, ApplyAsync);

        // Assert
        Assert.Equal((true, false), outcomes);
    }

    [Theory]
    [DatabaseLines]
    public async Task ReleaseBlockAsync_SameBlockTwice_ReleasesItOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var race = await DeliveryRace.StartAsync(
            database,
            "DELETE",
            "ScimSecurityEventDeliveries",
            cancellationToken);

        var services = race.Arrangement.ServiceProvider;
        var store = services.GetRequiredService<IScimSetStore>();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var item = ScimPushOrderingValues.PushLab.Independent;
        await store.StageAsync(feed, false, item, PushLab.Digest, cancellationToken);
        await AddBlockAsync(services.GetRequiredService<ScimAdapterContext>(), feed, "PATCH", cancellationToken);
        var block = Assert.Single(await store.BlocksAsync(feed, 2, null, cancellationToken));
        var replacement = new ScimPreparedPublication(
            feed,
            "notice",
            [7],
            PushLab.Digest,
            null,
            [],
            block.Agreement);

        Task<bool> ReleaseAsync(
            IServiceProvider operations
        ) => operations
            .GetRequiredService<IScimSetStore>()
            .ReleaseBlockAsync(feed, block, replacement, cancellationToken);

        // Act
        var outcomes = await race.RunAsync(ReleaseAsync, ReleaseAsync);

        // Assert
        var blocks = await store.BlocksAsync(feed, 2, null, cancellationToken);
        var released = await services
            .GetRequiredService<IScimPushStore>()
            .InspectAsync(feed, "notice", cancellationToken);

        Assert.Equal((true, false), outcomes);
        Assert.Empty(blocks);
        Assert.NotNull(released);
    }

    // WHY: A block is staged by a resource write whose publication the host withholds; the row is written directly in
    // an approved unit so the race needs no publication authority. Its fields are the ones a withheld publication
    // stores. The test stages an item first, so the inventory of the source exists as in steady operation and the
    // racing units do not meet at its creation.
    private static async Task AddBlockAsync(
        ScimAdapterContext context,
        ScimSetFeed feed,
        string method,
        CancellationToken cancellationToken
    )
    {
        var scope = EfScimSetStore<ScimAdapterContext>.FeedKey(feed, false);
        var key = ScimIdentityReservation.KeyFor(scope, "blocked", "transaction");
        var session = context.GetService<ScimCreateSession>();
        session.Start();
        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            session.Bind(transaction);
            session.Approve(
                context.Add(
                    new ScimSetDelivery
                    {
                        Key = key,
                        Feed = scope,
                        Id = "transaction",
                        Digest = string.Empty,
                        Created = DateTimeOffset.UtcNow.UtcTicks,
                        Transaction = "transaction",
                        ResourceType = "User",
                        SubjectUri = "/Users/1",
                        Revision = 1,
                        Subject = "1",
                        Method = method,
                        Reason = "withheld",
                        Agreement = "agreement",
                        Paths = "[]",
                        DisclosureKey = "default",
                        DispatchOrder = 1,
                        DependencyKey = key,
                    }));

            session.AllowSave();
            await context.SaveChangesAsync(cancellationToken);
            session.AllowTransactionEnd();
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            session.Finish();
        }
    }
}
