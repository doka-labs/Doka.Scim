using Doka.Scim.Protocol.Events;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPushOrderingSpecification<TServer>
{
    // WHY: Publication times come from host clocks, which can step back. The later revision of a resource therefore
    // carries the earlier time here, with an unrelated publication between the two.
    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_LaterRevisionPublishedAtAnEarlierTime_NumbersTheRevisionsInRevisionOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, _ => { }, _ => { }, cancellationToken);
        await using var scope = host.CreateScope();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var now = DateTimeOffset.UtcNow.UtcTicks;
        await AddPublicationsAsync(
            scope.ServiceProvider.GetRequiredService<ScimAdapterContext>(),
            feed,
            [
                ("first-revision", "1", 1, now, null),
                ("second-revision", "1", 2, now - 1000, null),
                ("other", "9", 1, now - 500, null),
            ],
            cancellationToken);

        // Act
        await scope
            .ServiceProvider
            .GetRequiredService<IScimPushStore>()
            .BeginAsync(feed, ScimPushOrderingValues.PushLab.Policy, cancellationToken);

        // Assert
        var orders = await scope
            .ServiceProvider
            .GetRequiredService<ScimAdapterContext>()
            .Set<ScimSetDelivery>()
            .AsNoTracking()
            .OrderBy(row => row.DispatchOrder)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        Assert.Equal(["first-revision", "other", "second-revision"], orders);
    }

    // WHY: The first batch holds only the later revision; the earlier one lies beyond it with a later publication time.
    [Theory]
    [DatabaseLines]
    public async Task SequenceAsync_EarlierRevisionBeyondTheBatch_NumbersTheRevisionsInRevisionOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, _ => { }, _ => { }, cancellationToken);
        await using var scope = host.CreateScope();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var now = DateTimeOffset.UtcNow.UtcTicks;
        await AddPublicationsAsync(
            scope.ServiceProvider.GetRequiredService<ScimAdapterContext>(),
            feed,
            [
                ("second-revision", "1", 2, now - 1000, null),
                ("other", "9", 1, now - 500, null),
                ("first-revision", "1", 1, now, null),
                ("last", "8", 1, now + 500, null),
            ],
            cancellationToken);

        // Act
        await SequenceBatchAsync(scope.ServiceProvider, feed, 2, cancellationToken);
        var first = await NumberedAsync(scope.ServiceProvider, cancellationToken);
        await SequenceBatchAsync(scope.ServiceProvider, feed, 2, cancellationToken);
        var second = await NumberedAsync(scope.ServiceProvider, cancellationToken);

        // Assert
        Assert.Equal(["first-revision", "other"], first);
        Assert.Equal(["first-revision", "other", "second-revision", "last"], second);
    }

    [Theory]
    [DatabaseLines]
    public async Task BeginAsync_BacklogAboveOneBatch_NumbersEveryItemInPublicationOrder(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, _ => { }, _ => { }, cancellationToken);
        await using var scope = host.CreateScope();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        var now = DateTimeOffset.UtcNow.UtcTicks;
        var publications = Enumerable
            .Range(0, EfScimSetStore<ScimAdapterContext>.SequenceBatch + 1)
            .Select(index => ("item-" + index.ToString("D4", CultureInfo.InvariantCulture), "subject" + index, 1L,
                now + index, (byte[]?)null))
            .ToArray();

        await AddPublicationsAsync(
            scope.ServiceProvider.GetRequiredService<ScimAdapterContext>(),
            feed,
            publications,
            cancellationToken);

        // Act
        await scope
            .ServiceProvider
            .GetRequiredService<IScimPushStore>()
            .BeginAsync(feed, ScimPushOrderingValues.PushLab.Policy, cancellationToken);

        // Assert
        Assert.Equal(
            publications.Select(item => item.Item1),
            await NumberedAsync(scope.ServiceProvider, cancellationToken));
    }

    // WHY: The numbering holds the order row of the feed, so a backlog of large events must not pass through it.
    [Theory]
    [DatabaseLines]
    public async Task SequenceAsync_WaitingEvents_ReadsNoEventContent(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var observer = new ScimQueryObserver();
        await using var host = await ScimAdapterHost.StartAsync(
            database,
            _ => { },
            builder => builder.AddInterceptors(observer),
            cancellationToken);

        await using var scope = host.CreateScope();
        var feed = ScimPushOrderingValues.PushLab.Feed;
        await AddPublicationsAsync(
            scope.ServiceProvider.GetRequiredService<ScimAdapterContext>(),
            feed,
            [("event", "1", 1, DateTimeOffset.UtcNow.UtcTicks, [1, 2, 3])],
            cancellationToken);

        observer.Reads.Clear();

        // Act
        await SequenceBatchAsync(scope.ServiceProvider, feed, 1, cancellationToken);

        // Assert
        Assert.Contains(observer.Reads, text => text.Contains("DispatchOrder", StringComparison.Ordinal));
        Assert.DoesNotContain(
            observer.Reads,
            text => text.Contains(nameof(ScimSetDelivery.Content), StringComparison.Ordinal));
    }

    private static Task<bool> SequenceBatchAsync(
        IServiceProvider services,
        ScimSetFeed feed,
        int maximum,
        CancellationToken cancellationToken
    )
    {
        var context = services.GetRequiredService<ScimAdapterContext>();

        return services
            .GetRequiredService<EfScimStore<ScimAdapterContext>>()
            .RunReplayableMutationAsync(
                feed.Scope,
                (_, unitCancellationToken) => EfScimSetStore<ScimAdapterContext>.SequenceAsync(
                    context,
                    EfScimSetStore<ScimAdapterContext>.FeedKey(feed, false),
                    maximum,
                    unitCancellationToken),
                cancellationToken);
    }

    private static Task<string[]> NumberedAsync(
        IServiceProvider services,
        CancellationToken cancellationToken
    ) => services
        .GetRequiredService<ScimAdapterContext>()
        .Set<ScimSetDelivery>()
        .AsNoTracking()
        .Where(row => row.DispatchOrder != null)
        .OrderBy(row => row.DispatchOrder)
        .Select(row => row.Id)
        .ToArrayAsync(cancellationToken);

    /// <summary>
    /// Adds committed, unnumbered publications of User resources to the feed in an approved unit; a publication
    /// without content is blocked.
    /// </summary>
    private static async Task AddPublicationsAsync(
        ScimAdapterContext context,
        ScimSetFeed feed,
        (string Id, string Subject, long Revision, long Created, byte[]? Content)[] publications,
        CancellationToken cancellationToken
    )
    {
        var scope = EfScimSetStore<ScimAdapterContext>.FeedKey(feed, false);
        var session = context.GetService<ScimCreateSession>();
        session.Start();
        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            session.Bind(transaction);
            foreach (var (id, subject, revision, created, content) in publications)
            {
                session.Approve(
                    context.Add(
                        new ScimSetDelivery
                        {
                            Key = ScimIdentityReservation.KeyFor(scope, feed.Issuer, id),
                            Feed = scope,
                            Id = id,
                            Digest = string.Empty,
                            Content = content,
                            Reason = content is null
                                ? "unrepresentable"
                                : null,
                            Created = created,
                            ResourceType = "User",
                            SubjectUri = "/Users/" + subject,
                            Revision = revision,
                            Subject = subject,
                            Method = "PATCH",
                            DisclosureKey = EfScimSetStore<ScimAdapterContext>.DisclosureKey(feed),
                            Stage = 1,
                        }));
            }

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
