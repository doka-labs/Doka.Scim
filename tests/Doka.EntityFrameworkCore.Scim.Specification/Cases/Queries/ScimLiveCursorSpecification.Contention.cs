namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimLiveCursorSpecification<TServer>
{
    private const int PolicyUpdateAttempts = 10;

    private static ScimProvisioningScope PolicyScope => new("tenant", "source", "client");

    [Theory]
    [DatabaseLines]
    public async Task InvalidateAsync_EveryUpdateLostToOtherHosts_Answers503AfterTenAttempts(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lost = new LostPolicyUpdates();
        await using var services = await StartPolicyStoreAsync(database, lost, cancellationToken);
        await using var scope = services.CreateAsyncScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IScimCursorAuthorization>();
        await authorization.InvalidateAsync(PolicyScope, cancellationToken);
        lost.Remaining = PolicyUpdateAttempts;

        // Act
        var failure = await Record.ExceptionAsync(() => authorization.InvalidateAsync(PolicyScope, cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(0, lost.Remaining);
    }

    [Theory]
    [DatabaseLines]
    public async Task InvalidateAsync_LastAttemptWinsItsUpdate_EndsEarlierAuthorizations(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        var lost = new LostPolicyUpdates();
        await using var services = await StartPolicyStoreAsync(database, lost, cancellationToken);
        await using var scope = services.CreateAsyncScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IScimCursorAuthorization>();
        var stamp = await authorization.ObserveAsync(PolicyScope, "users", "1", _ => false, cancellationToken);
        var before = await authorization.IsCurrentAsync(PolicyScope, "users", stamp, cancellationToken);
        lost.Remaining = PolicyUpdateAttempts - 1;

        // Act
        await authorization.InvalidateAsync(PolicyScope, cancellationToken);
        var after = await authorization.IsCurrentAsync(PolicyScope, "users", stamp, cancellationToken);

        // Assert
        Assert.Equal((true, false), (before, after));
    }

    private static async Task<ServiceProvider> StartPolicyStoreAsync(
        ScimTestDatabase database,
        LostPolicyUpdates lost,
        CancellationToken cancellationToken
    )
    {
        var services = new ServiceCollection()
            .AddDbContext<PolicyContext>(builder =>
            {
                database.UseHost(builder);
                builder
                    .UseScimStore("Policy_")
                    .AddInterceptors(lost);
            })
            .AddScimResourceStore<PolicyContext>()
            .BuildServiceProvider();

        await using var scope = services.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<PolicyContext>()
            .Database
            .EnsureCreatedAsync(cancellationToken);

        return services;
    }

    /// <summary>
    /// Lets updates of the cursor policy report no changed row, as if another host had changed it in between.
    /// </summary>
    private sealed class LostPolicyUpdates : DbCommandInterceptor
    {
        internal int Remaining { get; set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Remaining == 0
                || !command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal))
            {
                return ValueTask.FromResult(result);
            }

            Remaining--;

            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(0));
        }
    }

    private sealed class PolicyContext : DbContext
    {
        public PolicyContext(
            DbContextOptions<PolicyContext> options
        ) : base(options) { }
    }
}
