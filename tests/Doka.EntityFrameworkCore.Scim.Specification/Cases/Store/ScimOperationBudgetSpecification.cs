namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The processing budget of an operation that expires during its database work.</summary>
public abstract class ScimOperationBudgetSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimOperationBudgetSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines(ScimBudgetIntegration.Local)]
    [DatabaseLines(ScimBudgetIntegration.Shared)]
    [DatabaseLines(ScimBudgetIntegration.Durable)]
    public async Task CreateAsync_BudgetExpiresAtAnInsert_Throws503AndStoresNothing(
        int databaseLevel,
        int efLevel,
        ScimBudgetIntegration integration
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimOperationBudgetLab.StartAsync(database, integration, cancellationToken);
        lab.Step.AtCommand(IsUserInsert, ScimOperationBudgetValues.PastTheBudget);

        // Act
        var error = await Record.ExceptionAsync(() => lab.CreateAsync("alice", cancellationToken));

        // Assert
        AssertExhausted(error);
        Assert.Equal((0, 0, 0, 0), await lab.CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines(ScimBudgetIntegration.Local)]
    [DatabaseLines(ScimBudgetIntegration.Shared)]
    [DatabaseLines(ScimBudgetIntegration.Durable)]
    public async Task PatchAsync_BudgetExpiresAtAnUpdate_Throws503AndStoresNothing(
        int databaseLevel,
        int efLevel,
        ScimBudgetIntegration integration
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimOperationBudgetLab.StartAsync(database, integration, cancellationToken);
        var id = await lab.CreateAsync("alice", cancellationToken);
        var before = await lab.CountAsync(cancellationToken);
        lab.Step.AtCommand(IsResourceUpdate, ScimOperationBudgetValues.PastTheBudget);

        // Act
        var error = await Record.ExceptionAsync(() => lab.RenameAsync(id, cancellationToken));

        // Assert
        AssertExhausted(error);
        Assert.Equal(before, await lab.CountAsync(cancellationToken));
        var stored = await lab.GetAsync(id, cancellationToken);
        Assert.NotNull(stored);
        Assert.False(stored.Resource.TryGetProperty("displayName", out _));
    }

    // WHY: A commit that has started is not cancelled, so its outcome stays known and is the answer.
    [Theory]
    [DatabaseLines(ScimBudgetIntegration.Local, 1, 0)]
    [DatabaseLines(ScimBudgetIntegration.Shared, 1, 0)]
    [DatabaseLines(ScimBudgetIntegration.Durable, 0, 1)]
    public async Task CreateAsync_BudgetExpiresWhenTheCommitStarts_ReturnsTheStoredUser(
        int databaseLevel,
        int efLevel,
        ScimBudgetIntegration integration,
        int hostValues,
        int deliveries
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimOperationBudgetLab.StartAsync(database, integration, cancellationToken);
        lab.Step.AtCommit(ScimOperationBudgetValues.PastTheBudget);

        // Act
        var id = await lab.CreateAsync("alice", cancellationToken);

        // Assert
        Assert.Equal(1, lab.Step.Reached);
        Assert.NotNull(await lab.GetAsync(id, cancellationToken));
        Assert.Equal((1, hostValues, 1, deliveries), await lab.CountAsync(cancellationToken));
    }

    // WHY: Microsoft.Data.SqlClient reports a cancelled command as a SqlException.
    // https://github.com/dotnet/SqlClient/issues/26
    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_DriverReportsTheCancelledCommandAsAFailure_Throws503AndStoresNothing(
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

        lab.Step.AtCommand(
            IsUserInsert,
            ScimOperationBudgetValues.PastTheBudget,
            failure: () => new ScimTransientFailure());

        // Act
        var error = await Record.ExceptionAsync(() => lab.CreateAsync("alice", cancellationToken));

        // Assert
        AssertExhausted(error);
        Assert.Equal((0, 0, 0, 0), await lab.CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_EveryAttemptOfTheHostStrategyFails_SharesOneBudget(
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
            cancellationToken,
            retrying: true);

        lab.Step.AtCommand(
            IsUserInsert,
            TimeSpan.FromSeconds(20),
            repeats: true,
            failure: () => new ScimTransientFailure());

        // Act
        var error = await Record.ExceptionAsync(() => lab.CreateAsync("alice", cancellationToken));

        // Assert
        AssertExhausted(error);
        Assert.Equal(2, lab.Step.Reached);
    }

    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task GetAsync_BudgetExpiresAtTheQuery_Throws503(
        int databaseLevel,
        int efLevel,
        bool reportedAsFailure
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
        lab.Step.AtCommand(
            IsQuery,
            ScimOperationBudgetValues.PastTheBudget,
            failure: reportedAsFailure
                ? () => new ScimTransientFailure()
                : null);

        // Act
        var error = await Record.ExceptionAsync(() => lab.GetAsync(id, cancellationToken));

        // Assert
        AssertExhausted(error);
    }

    [Theory]
    [DatabaseLines(0)]
    [DatabaseLines(1)]
    public async Task SearchAsync_BudgetExpiresAtACommand_Throws503(
        int databaseLevel,
        int efLevel,
        int commandsBefore
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var lab = await ScimOperationBudgetLab.StartAsync(
            database,
            ScimBudgetIntegration.Local,
            cancellationToken);

        await lab.CreateAsync("alice", cancellationToken);
        lab.Step.AtCommand(IsQuery, ScimOperationBudgetValues.PastTheBudget, commandsBefore);

        // Act
        var error = await Record.ExceptionAsync(() => lab.SearchAsync(cancellationToken));

        // Assert
        AssertExhausted(error);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_CommandsTogetherOutlastTheBudget_Throws503(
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

        await lab.CreateAsync("alice", cancellationToken);
        lab.Step.AtCommand(IsQuery, TimeSpan.FromSeconds(20), repeats: true);

        // Act
        var error = await Record.ExceptionAsync(() => lab.SearchAsync(cancellationToken));

        // Assert
        AssertExhausted(error);
        Assert.Equal(2, lab.Step.Reached);
    }

    protected static void AssertExhausted(
        Exception? error
    )
    {
        var refused = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, refused.Status);
        Assert.Equal("The configured SCIM operation time was exhausted.", refused.Message);
    }

    private static bool IsUserInsert(
        string command
    ) => command.Contains("INSERT INTO", StringComparison.Ordinal)
        && command.Contains("Org_ScimUsers", StringComparison.Ordinal);

    private static bool IsResourceUpdate(
        string command
    ) => command.Contains("UPDATE", StringComparison.Ordinal)
        && command.Contains("SET", StringComparison.Ordinal)
        && command.Contains("Org_ScimResources", StringComparison.Ordinal);

    private static bool IsQuery(
        string command
    ) => command
        .TrimStart()
        .StartsWith("SELECT", StringComparison.Ordinal);
}

// WHY: A static field of the generic ScimOperationBudgetSpecification would exist once per server type.
internal static class ScimOperationBudgetValues
{
    /// <summary>One second more than the default budget.</summary>
    internal static readonly TimeSpan PastTheBudget = TimeSpan.FromSeconds(31);
}
