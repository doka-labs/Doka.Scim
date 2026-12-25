namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract class
    ScimOperationBudgetConcurrentWriteSpecification<TServer> : ScimOperationBudgetSpecification<TServer>
    where TServer : IScimConcurrentWriteServer
{
    protected ScimOperationBudgetConcurrentWriteSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_BudgetExpiresWhileItWaitsForALock_Throws503AndStoresNothing(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimOperationBudgetLab.StartAsync(
            database,
            ScimBudgetIntegration.Local,
            cancellationToken);

        var id = await lab.CreateAsync("alice", cancellationToken);
        var before = await lab.CountAsync(cancellationToken);
        await using var holder = lab.CreateHostScope();
        await using var observer = lab.CreateHostScope();
        var held = holder.ServiceProvider.GetRequiredService<ScimAdapterContext>();
        await using (await held.Database.BeginTransactionAsync(cancellationToken))
        {
            await held
                .Set<ScimResourceRecord>()
                .ExecuteUpdateAsync(set => set.SetProperty(row => row.DisplayName, "held"), cancellationToken);

            // Act
            var waiting = lab.RenameAsync(id, cancellationToken);
            await ScimLockWait.BlockedOrDoneAsync(
                observer.ServiceProvider.GetRequiredService<ScimAdapterContext>(),
                waiting,
                cancellationToken);

            var finishedEarly = waiting.IsCompleted;
            lab.Clock.Jump(ScimOperationBudgetValues.PastTheBudget);
            var error = await Record.ExceptionAsync(() => waiting);

            // Assert
            Assert.False(finishedEarly);
            AssertExhausted(error);
        }

        Assert.Equal(before, await lab.CountAsync(cancellationToken));
    }
}
