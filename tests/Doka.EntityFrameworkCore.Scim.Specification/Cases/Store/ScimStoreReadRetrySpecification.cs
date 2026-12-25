namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     Reads of the store that open a transaction of their own under a host strategy that retries on failure. EF Core
///     refuses such a transaction outside the strategy, so each read has to run through it as a whole.
/// </summary>
public abstract class ScimStoreReadRetrySpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    protected ScimStoreReadRetrySpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines]
    public async Task GetUserAsync_TransientFailure_ReadsAgain(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        rig.Failure.Armed = true;

        // Act
        var user = await rig.Store.GetUserAsync(
            ScimStoreReadRetryValues.Scope,
            rig.Id,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(rig.Id, user?.Id);
        Assert.True(rig.Failure.Matches > 1);
    }

    [Theory]
    [DatabaseLines]
    public async Task FindSubjectResourceIdAsync_TransientFailure_FindsTheResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        rig.Failure.Armed = true;

        // Act
        var id = await rig.Store.FindSubjectResourceIdAsync(
            ScimStoreReadRetryValues.Scope,
            ScimStoreReadRetryValues.SubjectKey,
            ScimIdentityResourceTypes.User,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(rig.Id, id);
        Assert.True(rig.Failure.Matches > 1);
    }

    [Theory]
    [DatabaseLines]
    public async Task CanRedirectAsync_TransientFailure_FindsTheResource(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var rig = await Rig.StartAsync(Server, databaseLevel, efLevel);
        rig.Failure.Armed = true;

        // Act
        var redirects = await ((IScimSubjectRedirectStore)rig.Store).CanRedirectAsync(
            ScimStoreReadRetryValues.Scope,
            ScimIdentityResourceTypes.User,
            rig.Id,
            "GET",
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(redirects);
        Assert.True(rig.Failure.Matches > 1);
    }

    /// <summary>A host with a retrying strategy that stores one user registered for a subject.</summary>
    private sealed class Rig : IAsyncDisposable
    {
        private readonly ScimTestDatabase _database;
        private readonly ScimAdapterHost _host;
        private readonly AsyncServiceScope _scope;

        private Rig(
            ScimTestDatabase database,
            ScimAdapterHost host,
            ScimFirstCommandFailure failure
        )
        {
            _database = database;
            _host = host;
            _scope = host.CreateScope();
            Failure = failure;
            Store = _scope.ServiceProvider.GetRequiredService<EfScimStore<ScimAdapterContext>>();
        }

        internal ScimFirstCommandFailure Failure { get; }

        internal string Id { get; private set; } = "";

        internal EfScimStore<ScimAdapterContext> Store { get; }

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _host.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<Rig> StartAsync(
            TServer server,
            int databaseLevel,
            int efLevel
        )
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var failure = new ScimFirstCommandFailure(_ => true, () => new ScimTransientFailure()) { Armed = false };
            var database = await server.CreateAsync(databaseLevel, efLevel, cancellationToken);
            var host = await ScimAdapterHost.StartAsync(
                database,
                services => services.AddScoped<IExecutionStrategyFactory, ScimRetryingExecutionStrategyFactory>(),
                options => options.AddInterceptors(failure),
                cancellationToken);

            var rig = new Rig(database, host, failure);
            var user = await rig.Store.CreateForSubjectAsync(
                ScimStoreReadRetryValues.Scope,
                ScimStoreReadRetryValues.SubjectKey,
                ScimIdentityResourceTypes.User,
                ScimResourceInputValidator.Parse(
                    """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}"""u8.ToArray(),
                    ScimIdentityResourceTypes.User),
                cancellationToken);

            rig.Id = user
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The user has no id.");

            return rig;
        }
    }
}
