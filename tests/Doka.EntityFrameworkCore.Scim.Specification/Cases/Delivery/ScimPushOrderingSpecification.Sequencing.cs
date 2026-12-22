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
