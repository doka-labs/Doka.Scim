namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimIdentitySearchSpecification<TServer>
{
    [Theory]
    [DatabaseLines(false)]
    [DatabaseLines(true)]
    public async Task SearchAsync_SerializationConflictOnce_SearchesAgainAndCountsTheRepeat(
        int databaseLevel,
        int efLevel,
        bool wrapped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var conflict = new ScimFirstCommandFailure(ReadsUsers, () => new ScimSerializationConflict());
        await using var measured = await MeasuredSearch.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            cancellationToken,
            builder =>
            {
                builder.AddInterceptors(conflict);

                // WHY: The default strategy of SQL Server wraps a transient failure itself, and a replaced service
                // would cost one of the few internal service providers a process may hold there.
                if (wrapped
                    && !ScimRetryingExecutionStrategy.SetsStrategyAsOption(builder))
                {
                    builder.ReplaceService<IExecutionStrategyFactory, WrappingStrategyFactory>();
                }
            });

        using var telemetry = new ScimTelemetryCapture();

        // Act
        var page = await measured.SearchAsync(measured.Request, cancellationToken);

        // Assert
        Assert.Empty(page.Resources);
        Assert.True(conflict.Matches > 1);
        Assert.Equal(
            (1L, 1L),
            (telemetry.Count("doka.scim.store.conflicts", "serialization"),
                telemetry.Count("doka.scim.store.repeats", "read")));
    }

    [Theory]
    [DatabaseLines(false, 5)]
    [DatabaseLines(true, 1)]
    public async Task SearchAsync_SerializationConflictPersists_Returns503(
        int databaseLevel,
        int efLevel,
        bool hostRetries,
        int attempts
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var conflict = new ScimFirstCommandFailure(ReadsUsers, () => new ScimSerializationConflict(), int.MaxValue);
        await using var measured = await MeasuredSearch.StartAsync(
            Server,
            databaseLevel,
            efLevel,
            cancellationToken,
            builder =>
            {
                builder.AddInterceptors(conflict);
                if (hostRetries)
                {
                    ScimRetryingExecutionStrategy.Use(builder);
                }
            });

        // Act
        var error = await Record.ExceptionAsync(() => measured.SearchAsync(measured.Request, cancellationToken));

        // Assert
        var busy = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((503, "The provisioning inventory is busy."), (busy.Status, busy.Message));
        Assert.Equal(attempts, conflict.Matches);
    }

    private static bool ReadsUsers(
        string command
    ) => command
            .TrimStart()
            .StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)
        && command.Contains("Metrics_ScimResources", StringComparison.Ordinal);

    /// <summary>
    ///     Creates a strategy that repeats nothing and wraps a transient failure, as the default strategy of SQL Server
    ///     does.
    /// </summary>
    [UsedImplicitly]
    private sealed class WrappingStrategyFactory : IExecutionStrategyFactory
    {
        private readonly ExecutionStrategyDependencies _dependencies;

        public WrappingStrategyFactory(
            ExecutionStrategyDependencies dependencies
        )
        {
            _dependencies = dependencies;
        }

        public IExecutionStrategy Create() => new WrappingStrategy(_dependencies);
    }

    private sealed class WrappingStrategy : IExecutionStrategy
    {
        private readonly ExecutionStrategyDependencies _dependencies;

        internal WrappingStrategy(
            ExecutionStrategyDependencies dependencies
        )
        {
            _dependencies = dependencies;
        }

        public bool RetriesOnFailure => false;

        public TResult Execute<TState, TResult>(
            TState state,
            Func<DbContext, TState, TResult> operation,
            Func<DbContext, TState, ExecutionResult<TResult>>? verifySucceeded
        ) => operation(_dependencies.CurrentContext.Context, state);

        public async Task<TResult> ExecuteAsync<TState, TResult>(
            TState state,
            Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
            Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
            CancellationToken cancellationToken = default
        )
        {
            try
            {
                return await operation(_dependencies.CurrentContext.Context, state, cancellationToken);
            }
            catch (DbException error)
            {
                throw new InvalidOperationException("The failure is likely transient.", error);
            }
        }
    }
}
