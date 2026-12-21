namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedTransactionSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task CreateAsync_CreatorWithoutTheGrant_IsDeniedAndCreatesNoAccount(
        int databaseLevel,
        int efLevel,
        bool rejectAfterTargetSave
    )
    {
        // Arrange
        await using var rig = await StagingRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new Behavior(false, rejectAfterTargetSave),
            withProfile: false);

        // Act
        var attempt = await ScimHostAdminCreation.CreateAsync(rig.Channel, false, TestCancellationToken);

        // Assert
        Assert.True(attempt.Denied);
        Assert.Null(attempt.Id);
        var source = await ScimHostAdminCreation.ReadSourceAsync(rig.Primary, TestCancellationToken);
        Assert.Equal(0, source.Users);
        Assert.Empty(source.Journal);
        Assert.Empty(await rig.ReadAccountsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_HostRejectsAfterTheTargetSave_RollsBackBothContexts(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await StagingRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new Behavior(false, true),
            withProfile: false);

        await ScimHostAdminCreation.CreateAsync(rig.Channel, false, TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => ScimHostAdminCreation.CreateAsync(
            rig.Channel,
            true,
            TestCancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        await using var observed = rig.Provider.CreateAsyncScope();
        var committed = observed.ServiceProvider.GetRequiredService<Store>();
        var source = await ScimHostAdminCreation.ReadSourceAsync(committed, TestCancellationToken);
        Assert.Equal(0, source.Users);
        Assert.Empty(source.Journal);
        Assert.Empty(await rig.ReadAccountsAsync());
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_AllowedCreator_CommitsTheResourceAndTheAccount(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await StagingRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new Behavior(false, false),
            withProfile: false);

        await ScimHostAdminCreation.CreateAsync(rig.Channel, false, TestCancellationToken);

        // Act
        var attempt = await ScimHostAdminCreation.CreateAsync(rig.Channel, true, TestCancellationToken);

        // Assert
        var id = Assert.IsType<string>(attempt.Id);
        await using var observed = rig.Provider.CreateAsyncScope();
        var committed = observed.ServiceProvider.GetRequiredService<Store>();
        var source = await ScimHostAdminCreation.ReadSourceAsync(committed, TestCancellationToken);
        Assert.Equal(1, source.Users);
        Assert.Equal([ScimHostAdminCreation.CreatedEntry(id)], source.Journal);
        Assert.Equal(
            id,
            Assert.Single(await rig.ReadAccountsAsync())
                .Subject);
    }

    [Theory]
    [DatabaseLines]
    public async Task SaveChangesAsync_LocalProfileOverrideOnTheTarget_KeepsTheCreationJournal(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await StagingRig.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            new Behavior(false, false),
            withProfile: false);

        await ScimHostAdminCreation.CreateAsync(rig.Channel, false, TestCancellationToken);
        var attempt = await ScimHostAdminCreation.CreateAsync(rig.Channel, true, TestCancellationToken);
        var id = attempt.Id ?? throw new InvalidOperationException("The allowed creator created nothing.");
        var local = await rig.Target.Accounts.SingleAsync(TestCancellationToken);
        local.Login = "local-profile-override";

        // Act
        await rig.Target.SaveChangesAsync(TestCancellationToken);

        // Assert
        await using var observed = rig.Provider.CreateAsyncScope();
        var committed = observed.ServiceProvider.GetRequiredService<Store>();
        var source = await ScimHostAdminCreation.ReadSourceAsync(committed, TestCancellationToken);
        Assert.Equal(1, source.Users);
        Assert.Equal([ScimHostAdminCreation.CreatedEntry(id)], source.Journal);
    }
}
