namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// A patch that activates a user is coupled to its lifecycle SET: a rejected commit leaves no trace, a commit with
/// a lost confirmation keeps both, and a replay adds nothing.
/// </summary>
public abstract partial class ScimCoupledLifecycleSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimCoupledLifecycleSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_CommitRejectedBeforeTheDatabase_ThrowsTheRejection(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await LifecycleLab.StartAsync(database, cancellationToken);

        // Act
        var failure = await lab.RejectBeforeCommitAsync();

        // Assert
        Assert.IsType<CommitRejected>(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_CommitRejectedBeforeTheDatabase_HadStagedTheNoticeAndTheActivationSet(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await LifecycleLab.StartAsync(database, cancellationToken);

        // Act
        await lab.RejectBeforeCommitAsync();

        // Assert
        Assert.Equal(2, lab.Fault.RejectedDeliveries);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_CommitRejectedBeforeTheDatabase_KeepsTheInactiveUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await LifecycleLab.StartAsync(database, cancellationToken);

        // Act
        await lab.RejectBeforeCommitAsync();

        // Assert
        var stored = await lab.ReadAsync();
        Assert.NotNull(stored);
        Assert.Equal(lab.Created.Revision, stored.Revision);
        Assert.False(stored.Resource.TryGetProperty("active", out _));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_CommitRejectedBeforeTheDatabase_KeepsOnlyTheCreationSet(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await LifecycleLab.StartAsync(database, cancellationToken);

        // Act
        await lab.RejectBeforeCommitAsync();

        // Assert
        Assert.Single(await lab.DeliverAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ConfirmationLostAfterTheCommit_ThrowsTheLoss(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await LifecycleLab.StartAsync(database, cancellationToken);
        await lab.ArrangeRejectedAsync();

        // Act
        var failure = await lab.LoseConfirmationAsync();

        // Assert
        Assert.IsType<ConfirmationLost>(failure);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ConfirmationLostAfterTheCommit_KeepsTheActivatedUser(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await LifecycleLab.StartAsync(database, cancellationToken);
        await lab.ArrangeRejectedAsync();

        // Act
        await lab.LoseConfirmationAsync();

        // Assert
        var view = await lab.ReadAsync();
        Assert.NotNull(view);
        Assert.Equal(lab.Created.Revision + 1, view.Revision);
        Assert.True(
            view
                .Resource
                .GetProperty("active")
                .GetBoolean());
    }

    [Theory]
    [DatabaseLines]
    public async Task RecoverAsync_EveryDeliveredSet_VerifiesWithItsIdAndTheUserUri(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await LifecycleLab.StartAsync(database, cancellationToken);
        await lab.ArrangeCommittedAsync();

        // Act
        var recovered = await lab.RecoverAllAsync();

        // Assert
        Assert.All(
            recovered,
            set => Assert.Equal(
                set.ItemId,
                set
                    .Claims
                    .GetProperty("jti")
                    .GetString()));

        Assert.All(
            recovered,
            set => Assert.Equal(
                "/Users/" + lab.Id,
                set
                    .Claims
                    .GetProperty("sub_id")
                    .GetProperty("uri")
                    .GetString()));
    }

    [Theory]
    [DatabaseLines]
    public async Task RecoverAsync_DeliveredSets_ShareTheTransactionOfThePatchNoticeAndTheActivation(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await LifecycleLab.StartAsync(database, cancellationToken);
        await lab.ArrangeCommittedAsync();

        // Act
        var recovered = await lab.RecoverAllAsync();

        // Assert
        var events = recovered.ToDictionary(
            set => set
                .Claims
                .GetProperty("events")
                .EnumerateObject()
                .Single()
                .Name,
            set => set
                .Claims
                .GetProperty("txn")
                .GetString(),
            StringComparer.Ordinal);

        Assert.Equal(3, events.Count);
        Assert.Equal(events[LifecycleLab.EventPrefix + "patch:notice"], events[LifecycleLab.EventPrefix + "activate"]);

        Assert.NotEqual(
            events[LifecycleLab.EventPrefix + "create:notice"],
            events[LifecycleLab.EventPrefix + "activate"]);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ReplayAfterTheLostConfirmation_KeepsTheRevisionAndTheResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await LifecycleLab.StartAsync(database, cancellationToken);
        await lab.ArrangeCommittedAsync();
        var view = await lab.ReadAsync() ?? throw new InvalidOperationException("The committed user is missing.");

        // Act
        await lab.ApplyAsync();

        // Assert
        var final = await lab.ReadAsync();
        Assert.NotNull(final);
        Assert.Equal(view.Revision, final.Revision);
        Assert.True(JsonElement.DeepEquals(view.Resource, final.Resource));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ReplayAfterTheLostConfirmation_DeliversNoFurtherSet(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await LifecycleLab.StartAsync(database, cancellationToken);
        await lab.ArrangeCommittedAsync();
        var originals = await lab.DeliverAsync();

        // Act
        await lab.ApplyAsync();

        // Assert
        var remaining = await lab.DeliverAsync();
        Assert.Equal(
            originals
                .Select(item => item.Id)
                .Order(StringComparer.Ordinal)
                .ToArray(),
            remaining
                .Select(item => item.Id)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }
}
