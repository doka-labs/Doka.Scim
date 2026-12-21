using Doka.Scim.Protocol.Accounts;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimAccountProjectionSpecification<TServer>
{
    [Theory]
    [DatabaseLines("atomic")]
    [DatabaseLines("shared")]
    [DatabaseLines("separate")]
    public async Task PendingActivationAsync_ActorWithoutTheRight_Throws(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var initial = await InitialMapping.StartAsync(database, db, mode);
        var nobody = new ScimProvisioningScope("tenant", "hr", "nobody");

        // Act
        var error = await Record.ExceptionAsync(() => initial.Admin.PendingActivationAsync(
            nobody,
            "app",
            10,
            TestCancellationToken));

        // Assert
        Assert.IsType<UnauthorizedAccessException>(error);
    }

    [Theory]
    [DatabaseLines("atomic")]
    [DatabaseLines("shared")]
    [DatabaseLines("separate")]
    public async Task PendingActivationAsync_ExistingScopedMember_ListsItWithoutResolvingAnAccount(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var initial = await InitialMapping.StartAsync(database, db, mode);

        // Act
        var pending = await initial.Admin.PendingActivationAsync(Hr, "app", 10, TestCancellationToken);

        // Assert
        Assert.Equal(
            initial.User,
            Assert.Single(pending)
                .UserId);

        Assert.Equal(0, initial.Host.Resolutions);
    }

    [Theory]
    [DatabaseLines("atomic")]
    [DatabaseLines("shared")]
    [DatabaseLines("separate")]
    public async Task ActivateAsync_CandidateOfAnotherSource_Returns404(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var initial = await InitialMapping.StartAsync(database, db, mode);
        var candidate = await initial.CandidateAsync();

        // Act
        var error = await Record.ExceptionAsync(() => initial.Admin.ActivateAsync(
            Csv,
            candidate,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            404,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("atomic")]
    [DatabaseLines("shared")]
    [DatabaseLines("separate")]
    public async Task ActivateAsync_CandidateOfAnotherGeneration_Returns412(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var initial = await InitialMapping.StartAsync(database, db, mode);
        var candidate = await initial.CandidateAsync();

        // Act
        var error = await Record.ExceptionAsync(() => initial.Admin.ActivateAsync(
            Hr,
            candidate with { ProposedGeneration = 2 },
            TestCancellationToken));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("atomic")]
    [DatabaseLines("shared")]
    [DatabaseLines("separate")]
    public async Task ActivateAsync_SubjectChangedSinceTheCandidate_Returns412(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var initial = await InitialMapping.StartAsync(database, db, mode);
        var candidate = await initial.CandidateAsync();
        await SetStatus(initial.Original, Hr, initial.User, false);

        // Act
        var error = await Record.ExceptionAsync(() => initial.Admin.ActivateAsync(
            Hr,
            candidate,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines("atomic")]
    [DatabaseLines("shared")]
    [DatabaseLines("separate")]
    public async Task ActivateAsync_CurrentCandidate_LinksOnlyItsSourceWithOneResolution(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var initial = await InitialMapping.StartAsync(database, db, mode);
        var candidate = await initial.RefreshedCandidateAsync();

        // Act
        await initial.Admin.ActivateAsync(Hr, candidate, TestCancellationToken);

        // Assert
        Assert.Empty(await initial.Admin.PendingActivationAsync(Hr, "app", 10, TestCancellationToken));
        Assert.Single(await initial.Admin.PendingActivationAsync(Csv, "app", 10, TestCancellationToken));
        Assert.Equal(1, initial.Host.Resolutions);
    }

    [Theory]
    [DatabaseLines("atomic")]
    [DatabaseLines("shared")]
    public async Task ActivateAsync_CurrentCandidateOfAnInlineProjection_GrantsTheExistingGroupRight(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var initial = await InitialMapping.StartAsync(database, db, mode);
        var candidate = await initial.RefreshedCandidateAsync();

        // Act
        await initial.Admin.ActivateAsync(Hr, candidate, TestCancellationToken);

        // Assert
        Assert.Equal(["reader"], await ProviderRights(db));
    }

    [Theory]
    [DatabaseLines]
    public async Task DispatchAsync_ActivationOfTheDurableProjection_DeliversTheExistingGroupRight(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var initial = await InitialMapping.StartAsync(database, db, "separate");
        await initial.Admin.ActivateAsync(Hr, await initial.RefreshedCandidateAsync(), TestCancellationToken);
        RequireOutcome(0, initial.Receiver.Delivered.Count);
        var delivery = initial
            .Services
            .GetRequiredService<IScimDeliveryRegistration>()
            .Resolve(initial.Services);

        // Act
        var progress = await delivery.DispatchAsync(TestCancellationToken);

        // Assert
        Assert.Equal(ScimDeliveryProgress.Confirmed, progress);
        Assert.Contains("reader", initial.Receiver.Payload.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [DatabaseLines("atomic")]
    [DatabaseLines("shared")]
    [DatabaseLines("separate")]
    public async Task ActivateAsync_CandidateOfALinkDetachedSinceItsActivation_Returns412AndKeepsItDetached(
        int databaseLevel,
        int efLevel,
        string mode
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var connection = await OpenAsync(database);
        await using var db = Create(database, connection);
        await using var initial = await InitialMapping.StartAsync(database, db, mode);
        var candidate = await initial.RefreshedCandidateAsync();
        await initial.Admin.ActivateAsync(Hr, candidate, TestCancellationToken);
        var link = await initial.Admin.InspectAsync(Hr, "app", initial.User, TestCancellationToken)
            ?? throw new InvalidOperationException("The activated link is missing.");

        await initial.Admin.DetachAsync(Hr, "app", initial.User, link.Revision, TestCancellationToken);
        await using var fresh = Create(database, connection);
        var mapping = new ScimAccountMapping<Db>(initial.Policy, initial.Host, TimeProvider.System);
        var restored = new ScimAccountAdministration<Db>(CreateStore(fresh, mapping), [mapping]);

        // Act
        var error = await Record.ExceptionAsync(() => restored.ActivateAsync(Hr, candidate, TestCancellationToken));

        // Assert
        Assert.Equal(
            412,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        var detached = await restored.InspectAsync(Hr, "app", initial.User, TestCancellationToken);
        Assert.NotNull(detached);
        Assert.True(detached.Detached);
        Assert.Equal(1, initial.Host.Resolutions);
    }

    /// <summary>
    /// Users of two sources and a group membership written before any account mapping, and the services of the
    /// first mapping in the integration mode of the case.
    /// </summary>
    private sealed class InitialMapping : IAsyncDisposable
    {
        private readonly IServiceScope _access;
        private readonly ServiceProvider _provider;

        private InitialMapping(
            ServiceProvider provider,
            Host host,
            Receiver receiver,
            ScimAccountPolicy policy,
            EfScimStore<Db> original,
            string user
        )
        {
            _provider = provider;
            _access = provider.CreateScope();
            Host = host;
            Receiver = receiver;
            Policy = policy;
            Original = original;
            User = user;
        }

        internal Host Host { get; }

        internal Receiver Receiver { get; }

        internal ScimAccountPolicy Policy { get; }

        internal EfScimStore<Db> Original { get; }

        internal string User { get; }

        internal IServiceProvider Services => _access.ServiceProvider;

        internal ScimAccountAdministration<Db> Admin => Services.GetRequiredService<ScimAccountAdministration<Db>>();

        public ValueTask DisposeAsync()
        {
            _access.Dispose();
            return _provider.DisposeAsync();
        }

        internal static async Task<InitialMapping> StartAsync(
            ScimTestDatabase database,
            Db db,
            string mode
        )
        {
            var original = CreateStore(db);
            var user = (await original.CreateUserAsync(
                Hr,
                new ScimUserCreate("source", Active: true),
                TestCancellationToken)).Id;

            await original.CreateUserAsync(Csv, new ScimUserCreate("other"), TestCancellationToken);
            var group = (await original.CreateGroupAsync(Hr, new ScimGroupCreate("existing"), TestCancellationToken))
                .Id;

            await SetMembers(original, Hr, group, "existing", user);
            var host = new Host { Automatic = true };
            var receiver = new Receiver();
            var policy = new ScimAccountPolicy(
                "tenant",
                "app",
                3,
                "hr",
                [new ScimGroupRight("hr", group, "rule", "reader")]) { LinkedTenants = ["partner"] };

            var services = new ServiceCollection()
                .AddSingleton(db)
                .AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>()
                .AddSingleton(TimeProvider.System)
                .AddScoped<EfScimStore<Db>>()
                .AddSingleton(host)
                .AddSingleton(receiver);

            Register(services, database, mode, policy);

            return new InitialMapping(services.BuildServiceProvider(), host, receiver, policy, original, user);
        }

        internal async Task<ScimAccountActivation> CandidateAsync() => (await Admin.PendingActivationAsync(
            Hr,
            "app",
            10,
            TestCancellationToken)).Single();

        /// <summary>
        /// Takes a candidate, changes the subject twice and returns the candidate of its current state.
        /// </summary>
        internal async Task<ScimAccountActivation> RefreshedCandidateAsync()
        {
            await CandidateAsync();
            await SetStatus(Original, Hr, User, false);
            await SetStatus(Original, Hr, User, true);

            return await CandidateAsync();
        }

        private static void Register(
            IServiceCollection services,
            ScimTestDatabase database,
            string mode,
            ScimAccountPolicy policy
        )
        {
            // WHY: The options callback below is kept by the service registration; it binds the method of the
            // database instead of capturing the variable that the case disposes.
            Func<DbContextOptionsBuilder, DbConnection, DbContextOptionsBuilder> useHost = database.UseHost;
            switch (mode)
            {
                case "atomic":
                    services.AddScimAccountProjection<Db, Host>(policy);

                    break;
                case "shared":
                    services.AddScimSharedAccountProjection<Db, Db, Host>(
                        policy,
                        (_, open, options) => useHost(options, open));

                    break;
                default:
                    services.AddScimDurableAccountProjection<Db, Host, Receiver>(policy, "account-admin");

                    break;
            }
        }
    }
}
