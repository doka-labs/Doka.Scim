namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimSharedTransactionSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_StoreAndTargetWithARetryingStrategy_StagesTheAccountInTheSharedTransaction(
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
            false,
            options => options.ReplaceService<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>());

        // Act
        var created = await rig.CreateAliceAsync();

        // Assert
        var account = Assert.Single(await rig.ReadAccountsAsync());
        Assert.Equal(IdOf(created), account.Subject);
    }
}
