namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAdapterSpecification<TServer>
{
    [Theory]
    [DatabaseLines]
    public async Task ExchangeAsync_TransientFailureWhileStoringTheCharge_StartsAgainAndChargesOnce(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure =
            new ScimFirstCommandFailure(IsSearchRateInsert, () => new ScimTransientFailure()) { Armed = false };

        await using var host = await ScimAdapterHost.StartAsync(
            database,
            UseRetryingStrategy,
            builder => builder.AddInterceptors(failure),
            cancellationToken);

        var ledger = host.Provider.GetRequiredService<IScimSearchRateStorage>();
        var disagreements = new ConcurrentBag<string?>();
        failure.Armed = true;

        // Act
        var charged = await ledger.ExchangeAsync(
            [ScimAdapterValues.SharedBudget, ScimAdapterValues.ClientBudget],
            records => Charge(records, disagreements),
            cancellationToken);

        // Assert
        // WHY: The first attempt fails at its first insert; the second attempt inserts both budgets.
        Assert.True(charged);
        Assert.Equal(3, failure.Matches);
        Assert.Empty(disagreements);
        Assert.True(
            await ledger.ExchangeAsync(
                [ScimAdapterValues.SharedBudget, ScimAdapterValues.ClientBudget],
                records => records[ScimAdapterValues.SharedBudget] == "1"
                    && records[ScimAdapterValues.ClientBudget] == "1",
                cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExchangeAsync_TransientFailureAtTheCommit_ReportsAnUnknownOutcomeWithoutAnotherAttempt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var failure = new ScimTransientCommitFailure(context => context is ScimAdapterContext) { Armed = false };
        await using var host = await ScimAdapterHost.StartAsync(
            database,
            UseRetryingStrategy,
            builder => builder.AddInterceptors(failure),
            cancellationToken);

        var ledger = host.Provider.GetRequiredService<IScimSearchRateStorage>();
        var disagreements = new ConcurrentBag<string?>();
        failure.Armed = true;

        // Act
        var error = await Record.ExceptionAsync(() => ledger.ExchangeAsync(
            [ScimAdapterValues.SharedBudget, ScimAdapterValues.ClientBudget],
            records => Charge(records, disagreements),
            cancellationToken));

        // Assert
        failure.Armed = false;
        Assert.True(
            Assert.IsType<ScimSearchRateUnavailableException>(error)
                .OutcomeUnknown);

        Assert.Equal(1, failure.Commits);
        Assert.True(
            await ledger.ExchangeAsync(
                [ScimAdapterValues.SharedBudget, ScimAdapterValues.ClientBudget],
                records => records[ScimAdapterValues.SharedBudget] is null
                    && records[ScimAdapterValues.ClientBudget] is null,
                cancellationToken));
    }

    private static bool IsSearchRateInsert(
        string command
    ) => command
            .TrimStart()
            .StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)
        && command.Contains("ScimSearchRateState", StringComparison.Ordinal);

    private static void UseRetryingStrategy(
        IServiceCollection services
    ) => services.AddScoped<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>();
}
